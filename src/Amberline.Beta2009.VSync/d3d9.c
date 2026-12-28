/*
 * What the 0.9.22.14 beta needs on the computer of a player: VSync, and the characters of keyboards that are not American.
 * This file goes beside the game under the name of Windows' own d3d9.dll. It passes everything on to that one.
 *
 * VSync: the game always asks Direct3D for a picture that does not wait for the screen, and has no option for it. A single value is changed: how long a
 * picture waits. The game keeps the same settings for when its window comes back, so nothing else has to be followed.
 * Off with VSync=0 in the [General] section of DATA\CFG\game.cfg.
 *
 * Typing: the game asks Windows for the character of a key, Shift included, and then applies Shift once more from an American table (r3dConvertToKey).
 * On a French keyboard no key gives a digit or a "/". Here the table is passed over, in the memory of the running game; its file stays as it is.
 *
 * Keys: the game writes Q, W, E, R, A and S on its icons whatever the keys are. When the player chose others, the launcher leaves their names in
 * DATA\CFG\Input.ini, and they take the place of those letters in memory.
 *
 * Effects: they move with every picture instead of 30 times a second, and those without a place make no sound in the corner of the map, see effects.c.
 *
 * Built by build.sh.
 */
#define COBJMACROS
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <d3d9.h>
#include "effects.h"

typedef HRESULT (WINAPI *CreateDevice)(IDirect3D9 *, UINT, D3DDEVTYPE, HWND, DWORD, D3DPRESENT_PARAMETERS *, IDirect3DDevice9 **);

typedef int (WINAPI *ToAsciiExCall)(UINT, UINT, const BYTE *, LPWORD, UINT, HKL);

static HINSTANCE self;
static HMODULE windows;
static CreateDevice real_create_device;

/* The launcher knows this file by this name, and never replaces another d3d9.dll. */
__declspec(dllexport) const DWORD Beta2009VSync = 1;

static FARPROC real(const char *name)
{
    if (!windows)
    {
        WCHAR path[MAX_PATH + 16];
        UINT length = GetSystemDirectoryW(path, MAX_PATH);
        if (!length || length >= MAX_PATH) return NULL;
        lstrcpyW(path + length, L"\\d3d9.dll");
        windows = LoadLibraryW(path); /* twice at worst, with the same answer */
    }
    return windows ? GetProcAddress(windows, name) : NULL;
}

static BOOL beside(WCHAR *path, const WCHAR *file)
{
    DWORD length = GetModuleFileNameW(self, path, MAX_PATH);
    if (!length || length >= MAX_PATH) return FALSE;
    while (length && path[length - 1] != L'\\') length--;
    lstrcpyW(path + length, file);
    return TRUE;
}

static BOOL wanted(const WCHAR *what)
{
    WCHAR path[MAX_PATH + 32];
    return beside(path, L"DATA\\CFG\\game.cfg") && GetPrivateProfileIntW(L"General", what, 1, path) != 0;
}

/* Each letter is a string of its own in RiotLOL_Client_AB.exe, once for the icon and once for its description, with three empty bytes behind it. */
static const struct { WCHAR *name; char letter; DWORD icon, description; } keys[] =
{
    { L"Spell1", 'Q', 0x3EC818, 0x3DD95C }, { L"Spell2", 'W', 0x3EC824, 0x3DD960 }, { L"Spell3", 'E', 0x3EC830, 0x3DD964 },
    { L"Spell4", 'R', 0x3EC83C, 0x3DD968 }, { L"Summoner1", 'A', 0x3EC864, 0x3DD96C }, { L"Summoner2", 'S', 0x3EC870, 0x3DD970 },
};

static void put(BYTE *at, char letter, DWORD text)
{
    MEMORY_BASIC_INFORMATION there;
    DWORD before;
    if (!VirtualQuery(at, &there, sizeof there) || there.State != MEM_COMMIT || (there.Protect & (PAGE_NOACCESS | PAGE_GUARD))) return;
    if (*(DWORD *)at != (DWORD)(BYTE)letter) return; /* another program, or done already */
    if (!VirtualProtect(at, sizeof text, PAGE_READWRITE, &before)) return;
    *(DWORD *)at = text;
    VirtualProtect(at, sizeof text, before, &before);
}

static void name_keys(void)
{
    WCHAR path[MAX_PATH + 32], name[8];
    BYTE *game = (BYTE *)GetModuleHandleW(NULL);
    UINT i, n;
    if (!beside(path, L"DATA\\CFG\\Input.ini")) return;
    for (i = 0; i < sizeof keys / sizeof *keys; i++)
    {
        DWORD text = 0, length = GetPrivateProfileStringW(L"Beta2009", keys[i].name, L"", name, 8, path);
        if (!length || length > 3) continue;
        for (n = 0; n < length; n++) text |= (DWORD)(BYTE)name[n] << 8 * n;
        put(game + keys[i].icon, keys[i].letter, text);
        put(game + keys[i].description, keys[i].letter, text);
    }
}

static HRESULT WINAPI create_device(IDirect3D9 *d3d, UINT adapter, D3DDEVTYPE type, HWND window, DWORD flags, D3DPRESENT_PARAMETERS *how, IDirect3DDevice9 **device)
{
    HRESULT result;
    if (!how || how->PresentationInterval != D3DPRESENT_INTERVAL_IMMEDIATE) return real_create_device(d3d, adapter, type, window, flags, how, device);
    how->PresentationInterval = D3DPRESENT_INTERVAL_ONE;
    result = real_create_device(d3d, adapter, type, window, flags, how, device);
    if (SUCCEEDED(result)) return result;
    how->PresentationInterval = D3DPRESENT_INTERVAL_IMMEDIATE; /* as the game wanted it */
    return real_create_device(d3d, adapter, type, window, flags, how, device);
}

/* Where the game takes the character of a key. It is built for one address, so these are fixed. */
static BYTE *const call_of_table = (BYTE *)0x61e8b9;
static const BYTE before_table[] = {
    0xFF, 0x15, 0x64, 0x57, 0x79, 0x00,             /* call ToAsciiEx */
    0x83, 0xF8, 0x0A, 0x7E, 0x05, 0xB8, 0x0A, 0, 0, 0,
    0x80, 0x7C, 0x24, 0x2C, 0x00,                   /* is Shift down? */
    0x0F, 0x84, 0xE8, 0x00, 0x00, 0x00              /* no: over the table */
};
static const BYTE always[] = { 0xE9, 0xE9, 0x00, 0x00, 0x00, 0x90 };
static ToAsciiExCall *const entry_of_game = (ToAsciiExCall *)0x795764;

static ToAsciiExCall real_to_ascii;
static SHORT (WINAPI *key_state)(int);
static SHORT (WINAPI *key_now)(int);
static HKL (WINAPI *current_layout)(DWORD);
static UINT (WINAPI *map_key)(UINT, UINT, HKL);

/* An accent that waits for its letter. Windows would keep it itself, but the game asks for each key again when it goes up, which would use it up. */
static BYTE accent;
static UINT accent_key;

/* The letters with an accent, in the characters of Western Windows (1252), which the font of the game has. */
static BYTE with_accent(BYTE accent, BYTE letter)
{
    static const struct { BYTE accent; const char *plain; const char *marked; } all[] =
    {
        { '^', "aeiouAEIOU ", "\xE2\xEA\xEE\xF4\xFB\xC2\xCA\xCE\xD4\xDB^" },
        { 0xA8, "aeiouyAEIOU ", "\xE4\xEB\xEF\xF6\xFC\xFF\xC4\xCB\xCF\xD6\xDC\xA8" },
        { '`', "aeiouAEIOU ", "\xE0\xE8\xEC\xF2\xF9\xC0\xC8\xCC\xD2\xD9`" },
        { 0xB4, "aeiouyAEIOUY ", "\xE1\xE9\xED\xF3\xFA\xFD\xC1\xC9\xCD\xD3\xDA\xDD\xB4" },
        { '~', "anoANO ", "\xE3\xF1\xF5\xC3\xD1\xD5~" },
    };
    UINT i, n;
    for (i = 0; i < sizeof all / sizeof *all; i++)
        for (n = 0; all[i].accent == accent && all[i].plain[n]; n++)
            if ((BYTE)all[i].plain[n] == letter) return (BYTE)all[i].marked[n];
    return letter; /* they do not go together: the letter alone, since the game takes one character */
}

static void forget_dead_key_of_windows(HKL layout)
{
    static const BYTE nothing[256];
    WORD out[2];
    real_to_ascii(VK_SPACE, 0x39, nothing, out, 0, layout);
}

/* The code of a key is that of DirectInput: the scan code, with 0x80 for the keys that were added to the first keyboards. */
static int WINAPI to_ascii(UINT key, UINT scan, const BYTE *state, LPWORD out, UINT flags, HKL layout)
{
    static const char pad[] = "789\0" "456\0" "1230";
    int count, is_down;

    layout = current_layout(0); /* the game asks once and keeps the first */
    if (scan == 0xB5) { out[0] = '/'; return 1; }
    if (scan >= 0x47 && scan <= 0x52 && pad[scan - 0x47])
    {
        if (!(key_state(VK_NUMLOCK) & 1)) return 0;
        out[0] = (BYTE)pad[scan - 0x47];
        return 1;
    }
    if (scan == 0x53) key = VK_DECIMAL;
    else if (scan < 0x80) key = map_key(scan, 1 /* MAPVK_VSC_TO_VK */, layout);
    if (!key) return 0;

    is_down = (key_now(key) & 0x8000) != 0;
    count = real_to_ascii(key, scan, state, out, flags, layout);
    if (count < 0)
    {
        forget_dead_key_of_windows(layout);
        if (is_down) { accent = (BYTE)out[0]; accent_key = key; }
        return 0;
    }
    if (count == 1 && accent && is_down && key != accent_key)
    {
        out[0] = with_accent(accent, (BYTE)out[0]);
        accent = 0;
    }
    return count;
}

static BOOL is_readable(const void *at, SIZE_T size)
{
    MEMORY_BASIC_INFORMATION about;
    return VirtualQuery(at, &about, sizeof about) && about.State == MEM_COMMIT && !(about.Protect & (PAGE_NOACCESS | PAGE_GUARD))
        && (const BYTE *)at + size <= (const BYTE *)about.BaseAddress + about.RegionSize;
}

static void fix_typing(void)
{
    HMODULE user = GetModuleHandleW(L"user32.dll");
    BYTE *jump = call_of_table + sizeof before_table - sizeof always;
    DWORD before, i;
    if (!user || real_to_ascii || !is_readable(call_of_table, sizeof before_table) || !is_readable(entry_of_game, sizeof *entry_of_game)) return;
    for (i = 0; i < sizeof before_table; i++) if (call_of_table[i] != before_table[i]) return; /* another version of the game */
    key_state = (void *)GetProcAddress(user, "GetKeyState");
    key_now = (void *)GetProcAddress(user, "GetAsyncKeyState");
    current_layout = (void *)GetProcAddress(user, "GetKeyboardLayout");
    map_key = (void *)GetProcAddress(user, "MapVirtualKeyExA");
    if (!key_state || !key_now || !current_layout || !map_key) return;

    if (!VirtualProtect(entry_of_game, sizeof *entry_of_game, PAGE_READWRITE, &before)) return;
    real_to_ascii = *entry_of_game;
    *entry_of_game = to_ascii;
    VirtualProtect(entry_of_game, sizeof *entry_of_game, before, &before);
    if (!VirtualProtect(jump, sizeof always, PAGE_EXECUTE_READWRITE, &before)) return;
    for (i = 0; i < sizeof always; i++) ((volatile BYTE *)jump)[i] = always[i];
    VirtualProtect(jump, sizeof always, before, &before);
    FlushInstructionCache(GetCurrentProcess(), jump, sizeof always);
}

IDirect3D9 *WINAPI Direct3DCreate9(UINT version)
{
    IDirect3D9 *(WINAPI *create)(UINT) = (void *)real("Direct3DCreate9");
    IDirect3D9 *d3d = create ? create(version) : NULL;
    fix_typing();
    name_keys();
    if (wanted(L"SmoothEffects")) smooth_effects(is_readable);
    quiet_corner(is_readable);
    if (d3d && wanted(L"VSync"))
    {
        CreateDevice *entry = &d3d->lpVtbl->CreateDevice;
        DWORD before;
        if (*entry != create_device && VirtualProtect(entry, sizeof *entry, PAGE_EXECUTE_READWRITE, &before))
        {
            real_create_device = *entry;
            *entry = create_device;
            VirtualProtect(entry, sizeof *entry, before, &before);
        }
    }
    return d3d;
}

HRESULT WINAPI Direct3DCreate9Ex(UINT version, IDirect3D9Ex **d3d)
{
    HRESULT (WINAPI *create)(UINT, IDirect3D9Ex **) = (void *)real("Direct3DCreate9Ex");
    return create ? create(version, d3d) : D3DERR_NOTAVAILABLE;
}

void *WINAPI Direct3DShaderValidatorCreate9(void) { void *(WINAPI *f)(void) = (void *)real("Direct3DShaderValidatorCreate9"); return f ? f() : NULL; }
int WINAPI D3DPERF_BeginEvent(D3DCOLOR color, LPCWSTR name) { int (WINAPI *f)(D3DCOLOR, LPCWSTR) = (void *)real("D3DPERF_BeginEvent"); return f ? f(color, name) : -1; }
int WINAPI D3DPERF_EndEvent(void) { int (WINAPI *f)(void) = (void *)real("D3DPERF_EndEvent"); return f ? f() : -1; }
void WINAPI D3DPERF_SetMarker(D3DCOLOR color, LPCWSTR name) { void (WINAPI *f)(D3DCOLOR, LPCWSTR) = (void *)real("D3DPERF_SetMarker"); if (f) f(color, name); }
void WINAPI D3DPERF_SetRegion(D3DCOLOR color, LPCWSTR name) { void (WINAPI *f)(D3DCOLOR, LPCWSTR) = (void *)real("D3DPERF_SetRegion"); if (f) f(color, name); }
BOOL WINAPI D3DPERF_QueryRepeatFrame(void) { BOOL (WINAPI *f)(void) = (void *)real("D3DPERF_QueryRepeatFrame"); return f ? f() : FALSE; }
void WINAPI D3DPERF_SetOptions(DWORD options) { void (WINAPI *f)(DWORD) = (void *)real("D3DPERF_SetOptions"); if (f) f(options); }
DWORD WINAPI D3DPERF_GetStatus(void) { DWORD (WINAPI *f)(void) = (void *)real("D3DPERF_GetStatus"); return f ? f() : 0; }

BOOL WINAPI DllMain(HINSTANCE module, DWORD reason, LPVOID reserved)
{
    (void)reserved;
    if (reason == DLL_PROCESS_ATTACH) { self = module; DisableThreadLibraryCalls(module); }
    return TRUE;
}
