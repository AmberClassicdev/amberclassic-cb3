/*
 * Makes the effects of the spells move with every picture. The game moves its characters and shots with every picture, but the effects on them only
 * 30 times a second (GroupInstance::Simulate), so that on any screen of today they jump behind what they belong to.
 *
 * The 30 steps a second stay, at the same moments: they alone let new particles out, since how many come out depends on the length of a step
 * (SimpleEmitterInstance::Spawn drops what is left over of a particle). After them, one more step takes what is already there up to the time of the picture.
 *
 * Off with SmoothEffects=0 in the [General] section of DATA\CFG\game.cfg. Only the memory of the running game is changed, and only if every place in it
 * is as expected. The game does all this in one thread, unless DefaultParticleMultithreading is set, which nobody does: then they move as they did.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include "effects.h"

/* What is used of the objects of the game. */
#define FLOAT_AT(object, offset) (*(float *)((BYTE *)(object) + (offset)))
#define POINTER_AT(object, offset) (*(BYTE **)((BYTE *)(object) + (offset)))
enum
{
    MANAGER_FLAGS = 0x10, MANAGER_RATE = 0x7C,
    GROUP_PARTS = 0x0C, GROUP_SIMPLE_PARTS = 0x1C, GROUP_LAST_PLACE = 0x40, GROUP_PLACE = 0x4C, GROUP_START = 0x5C, GROUP_LAST_TIME = 0x60,
    SIMPLE_LAST_POSE = 0x64, SIMPLE_POSE = 0xE4
};

typedef struct { float x, y, z; } Place;
typedef struct { float m[16]; } Pose;

/* A group of emitters: when it last took one of its 30 steps, and where it was. */
typedef struct { BYTE *group; float start, time; Place place; } Group;
/* An emitter: its pose at the last of the 30 steps, and the numbers its particles drew by chance in it. */
typedef struct { BYTE *emitter; float time; Pose pose; } Emitter;
typedef struct { BYTE *owner; UINT seed; } Seed;

#define GROUPS 4096
#define EMITTERS 8192
#define NEIGHBOURS 4
static Group groups[GROUPS + NEIGHBOURS];
static Emitter emitters[EMITTERS + NEIGHBOURS];
static Seed seeds[EMITTERS + NEIGHBOURS];

static struct
{
    int is_ours, lets_out;      /* one of our steps is under way; it is one of the 30 */
    BYTE *group;
    float time; Place place;    /* the step before, of the 30 */
    float real_time; Place real_place; int is_swapped;
    UINT chance; int has_chance;
} now __asm__("_effects_now");

static int (__cdecl *random_number)(void);
static void (__cdecl *random_start)(UINT);

/* The entry of an object, or the one to write over for it. Losing one costs a little of a trail, no more. */
#define FIND(table, size, field, object) \
    UINT at = (UINT)(((UINT_PTR)(object) >> 3) * 2654435761u >> 16) & ((size) - 1), i; \
    for (i = 0; i < NEIGHBOURS; i++) if (table[at + i].field == (object)) return &table[at + i]; \
    for (i = 0; i < NEIGHBOURS; i++) if (!table[at + i].field) return &table[at + i]; \
    return &table[at + ((UINT_PTR)(object) >> 7) % NEIGHBOURS]

static Group *group_entry(BYTE *group) { FIND(groups, GROUPS, group, group); }
static Emitter *emitter_entry(BYTE *emitter) { FIND(emitters, EMITTERS, emitter, emitter); }
static Seed *seed_entry(BYTE *owner) { FIND(seeds, EMITTERS, owner, owner); }

/*
 * Some particles tremble: their size is drawn by chance at each step. The step of a picture draws the same numbers again as the step of the 30 before it,
 * so that they do not tremble faster than they did.
 */
static UINT new_seed(void) { UINT high = (UINT)random_number(); return high << 15 | (UINT)random_number(); }

static void start_chance(BYTE *owner)
{
    Seed *entry = seed_entry(owner);
    if (now.lets_out) { entry->owner = owner; entry->seed = new_seed(); }
    else if (entry->owner != owner) return;
    now.chance = new_seed();
    now.has_chance = 1;
    random_start(entry->seed);
}

static void end_chance(void)
{
    if (!now.has_chance) return;
    now.has_chance = 0;
    random_start(now.chance);
}

/* Emitters of flat particles. */

typedef void (__stdcall *Simple)(BYTE *, float, float);

static void __stdcall let_out_simple(BYTE *emitter, float time, float age)
{
    const Simple let_out = (Simple)0x72F200;
    Pose *last = (Pose *)(emitter + SIMPLE_LAST_POSE), real;
    Emitter *entry;
    int is_known;
    if (!now.is_ours) { let_out(emitter, time, age); return; }
    if (!now.lets_out) return;
    /* What comes out is spread between the last pose and this one: the last of the 30, not that of the last picture. */
    entry = emitter_entry(emitter);
    is_known = entry->emitter == emitter && entry->time == now.time;
    real = *last;
    if (is_known) *last = entry->pose;
    let_out(emitter, time, age);
    if (is_known) *last = real;
    entry->emitter = emitter;
    entry->time = time;
    entry->pose = *(Pose *)(emitter + SIMPLE_POSE);
}

static void __stdcall move_simple(BYTE *particles, float time, float end)
{
    const Simple move = (Simple)0x72DA10;
    if (now.is_ours) start_chance(particles);
    move(particles, time, end);
    end_chance();
}

/* Emitters of meshes, beams and trails: one function lets out, then moves. The hooks are at its start, where it is about to let out, and in between. */

void __cdecl effects_complex_start(void)
{
    end_chance();
    if (!now.is_ours || !now.lets_out) return;
    now.real_time = FLOAT_AT(now.group, GROUP_LAST_TIME);
    now.real_place = *(Place *)(now.group + GROUP_LAST_PLACE);
    FLOAT_AT(now.group, GROUP_LAST_TIME) = now.time;
    *(Place *)(now.group + GROUP_LAST_PLACE) = now.place;
    now.is_swapped = 1;
}

void __cdecl effects_complex_middle(BYTE *emitter)
{
    if (now.is_swapped)
    {
        FLOAT_AT(now.group, GROUP_LAST_TIME) = now.real_time;
        *(Place *)(now.group + GROUP_LAST_PLACE) = now.real_place;
        now.is_swapped = 0;
    }
    if (now.is_ours) start_chance(emitter);
}

void effects_at_start(void);
void effects_at_letting_out(void);
void effects_at_middle(void);
void effects_at_steps(void);
__asm__(
    ".text\n"
    "_effects_at_start:\n"
    "    pushal\n    call _effects_complex_start\n    popal\n"
    "    pushl %ebp\n    movl %esp, %ebp\n    andl $0xFFFFFFF8, %esp\n"
    "    pushl $0x5FF986\n    ret\n"
    "_effects_at_letting_out:\n"
    "    cmpl $0, _effects_now\n    je 1f\n"
    "    cmpl $0, _effects_now+4\n    je 2f\n"
    "1:  cmpl $0, 0x40(%esp)\n    je 2f\n"
    "    pushl $0x5FFD51\n    ret\n"
    "2:  pushl $0x600B79\n    ret\n"
    "_effects_at_middle:\n"
    "    pushal\n    pushl %ebx\n    call _effects_complex_middle\n    addl $4, %esp\n    popal\n"
    "    movb 0x1B(%esp), %al\n    movb %al, 0x10(%ebx)\n"
    "    pushl $0x600B80\n    ret\n"
    /* ebx: the manager, ebp: the group, esi: how many steps, [esp+50]: the time. An effect that already moves with every picture stays with the game,
     * and so do all if it moves them in several threads. */
    "_effects_at_steps:\n"
    "    testb $0x11, 0x10(%ebx)\n    jnz 3f\n"
    "    testb $4, 0x28(%ebp)\n    jnz 3f\n"
    "    pushl %ebx\n    pushl 0x54(%esp)\n    pushl %ebp\n    call _effects_move_group@12\n"
    "    pushl $0x60FE7B\n    ret\n"
    "3:  testl %esi, %esi\n    jle 4f\n"
    "    pushl $0x60FD53\n    ret\n"
    "4:  pushl $0x60FE7B\n    ret\n"
);

/* A part is given in esi. */
static void move_part(DWORD function, BYTE *part, float time)
{
    __asm__ volatile ("pushl %2\n\tcall *%1" : "+S" (part) : "D" (function), "m" (time) : "eax", "ecx", "edx", "ebx", "memory", "cc",
        "st", "st(1)", "st(2)", "st(3)", "st(4)", "st(5)", "st(6)", "st(7)");
}

static void move_parts(BYTE *group, float time)
{
    UINT i;
    Place *last = (Place *)(group + GROUP_LAST_PLACE), *place = (Place *)(group + GROUP_PLACE);
    if (last->x == -1 && last->y == -1 && last->z == -1) *last = *place; /* as the game does */
    for (i = 0; POINTER_AT(group, GROUP_PARTS) && i < (UINT)(POINTER_AT(group, GROUP_PARTS + 4) - POINTER_AT(group, GROUP_PARTS)) / 4; i++)
        move_part(0x731940, POINTER_AT(POINTER_AT(group, GROUP_PARTS), 4 * i), time);
    for (i = 0; POINTER_AT(group, GROUP_SIMPLE_PARTS) && i < (UINT)(POINTER_AT(group, GROUP_SIMPLE_PARTS + 4) - POINTER_AT(group, GROUP_SIMPLE_PARTS)) / 4; i++)
        move_part(0x744ED0, POINTER_AT(POINTER_AT(group, GROUP_SIMPLE_PARTS), 4 * i), time);
    end_chance();
    *last = *place;
    FLOAT_AT(group, GROUP_LAST_TIME) = time;
}

void __stdcall effects_move_group(BYTE *group, float time, BYTE *manager)
{
    const float rate = FLOAT_AT(manager, MANAGER_RATE); /* 30, or 20 and 15 in the lower qualities */
    const float last = FLOAT_AT(group, GROUP_LAST_TIME);
    Group *entry = group_entry(group);
    int steps, is_known = entry->group == group && entry->start == FLOAT_AT(group, GROUP_START) && entry->time <= last && (last - entry->time) * rate < 1.5f;
    float length;
    if (rate <= 0) return;
    length = 1 / rate;
    now.group = group;
    now.time = is_known ? entry->time : last;
    now.place = is_known ? entry->place : *(Place *)(group + GROUP_LAST_PLACE);
    now.is_ours = 1;
    steps = (int)((time - now.time) * rate);
    if (steps > 0)
    {
        now.lets_out = 1;
        while (steps-- > 0)
        {
            const float next = now.time + length;
            move_parts(group, next);
            now.time = next;
            now.place = *(Place *)(group + GROUP_PLACE);
        }
        entry->group = group;
        entry->start = FLOAT_AT(group, GROUP_START);
        entry->time = now.time;
        entry->place = now.place;
        is_known = 1;
    }
    now.lets_out = 0;
    /* Nothing has come out yet before the first step. */
    if (is_known && time - FLOAT_AT(group, GROUP_LAST_TIME) > .0005f) move_parts(group, time);
    now.is_ours = 0;
}

/* The places changed. A jump or a call takes five bytes; what is left of the instructions there is never reached. */
static const struct { DWORD at; BYTE size, call, before[11]; const void *to; } places[] =
{
    { 0x60FD4B, 8, 0, { 0x85, 0xF6, 0x0F, 0x8E, 0x28, 0x01, 0x00, 0x00 }, effects_at_steps },
    { 0x7307E4, 5, 1, { 0xE8, 0x17, 0xEA, 0xFF, 0xFF }, let_out_simple },
    { 0x73082C, 5, 1, { 0xE8, 0xDF, 0xD1, 0xFF, 0xFF }, move_simple },
    { 0x5FF980, 6, 0, { 0x55, 0x8B, 0xEC, 0x83, 0xE4, 0xF8 }, effects_at_start },
    { 0x5FFD46, 11, 0, { 0x83, 0x7C, 0x24, 0x40, 0x00, 0x0F, 0x84, 0x28, 0x0E, 0x00, 0x00 }, effects_at_letting_out },
    { 0x600B79, 7, 0, { 0x8A, 0x44, 0x24, 0x1B, 0x88, 0x43, 0x10 }, effects_at_middle },
};

void smooth_effects(BOOL (*is_readable)(const void *, SIZE_T))
{
    HMODULE c;
    DWORD before;
    UINT i, n;
    if (random_number || !is_readable((void *)0x7953DC, 4)) return;
    for (i = 0; i < sizeof places / sizeof *places; i++)
    {
        const BYTE *at = (const BYTE *)places[i].at;
        if (!is_readable(at, places[i].size)) return;
        for (n = 0; n < places[i].size; n++) if (at[n] != places[i].before[n]) return; /* another version of the game */
    }
    /* rand of the game, and srand of the same library */
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT, *(LPCWSTR *)0x7953DC, &c)) return;
    random_start = (void *)GetProcAddress(c, "srand");
    if (!random_start || GetProcAddress(c, "rand") != *(FARPROC *)0x7953DC) return;
    for (i = 0; i < sizeof places / sizeof *places; i++) if (!VirtualProtect((void *)places[i].at, places[i].size, PAGE_EXECUTE_READWRITE, &before)) return;
    random_number = *(int (__cdecl **)(void))0x7953DC;
    for (i = 0; i < sizeof places / sizeof *places; i++)
    {
        BYTE *at = (BYTE *)places[i].at;
        *at = places[i].call ? 0xE8 : 0xE9;
        *(DWORD *)(at + 1) = (DWORD)places[i].to - (places[i].at + 5);
        for (n = 5; n < places[i].size; n++) at[n] = 0x90;
        FlushInstructionCache(GetCurrentProcess(), at, places[i].size);
    }
    /* Only now: two of the places are in the same page. */
    for (i = 0; i < sizeof places / sizeof *places; i++) VirtualProtect((void *)places[i].at, places[i].size, PAGE_EXECUTE_READ, &before);
}

/*
 * An effect on a champion who is not on the screen is not given its place, and stays at 0, 0, 0: the corner of the map, beside the fountain of the blue team.
 * A camera there took it for an effect that comes into view (GroupInstance::OnEnterView, 0x60ee20), and played its sound: the last blow of Armsmaster's
 * Relentless Assault was heard at the blue fountain from anywhere on the map. An effect without a place is out of view.
 */
int effects_is_in_view(void);
__asm__(
    ".text\n"
    "_effects_is_in_view:\n" /* ebp: the group, its place at 4C; eax and edi for the function of the game */
    "    cmpl $0, 0x4C(%ebp)\n    jne 1f\n"
    "    cmpl $0, 0x50(%ebp)\n    jne 1f\n"
    "    cmpl $0, 0x54(%ebp)\n    jne 1f\n"
    "    xorl %eax, %eax\n    ret\n"
    "1:  pushl $0x608170\n    ret\n"
);

void quiet_corner(BOOL (*is_readable)(const void *, SIZE_T))
{
    static const BYTE before[5] = { 0xE8, 0x6C, 0x85, 0xFF, 0xFF };
    BYTE *at = (BYTE *)0x60FBFF;
    DWORD protection;
    UINT i;
    if (!is_readable(at, sizeof before)) return;
    for (i = 0; i < sizeof before; i++) if (at[i] != before[i]) return; /* another version of the game, or already done */
    if (!VirtualProtect(at, sizeof before, PAGE_EXECUTE_READWRITE, &protection)) return;
    *(DWORD *)(at + 1) = (DWORD)effects_is_in_view - (DWORD)(at + 5);
    VirtualProtect(at, sizeof before, protection, &protection);
    FlushInstructionCache(GetCurrentProcess(), at, sizeof before);
}
