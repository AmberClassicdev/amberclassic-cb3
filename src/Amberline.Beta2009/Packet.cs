using System.Buffers.Binary;
using System.Text;

namespace Amberline.Beta2009;

/// <summary>Packet numbers of client 0.9.22.14, as named in the symbol file shipped with it.</summary>
internal enum PacketId : byte
{
    QueryStatusReq = 3, QueryStatusAns = 4, StartSpawn = 5, CreateHero = 6, CreateNeutral = 7, CreateTurret = 8, EndSpawn = 12, StartGame = 13,
    CharSelected = 15, ClientReady = 16, IssueOrderReq = 20, SynchVersionC2S = 67, SynchVersionS2C = 68, SynchSimTimeS2C = 109,
    SynchSimTimeC2S = 110, SyncSimTimeFinalS2C = 111, WaypointGroup = 156, Pause = 24, SendGameNumber = 146, PingLoadInfoC2S = 148, PingLoadInfoS2C = 149,
    WaypointAcc = 155, Exit = 150, ReconnectC2S = 152, Reconnect = 153, ReconnectDone = 154, OnEnterVisiblity = 55, OnEnterLocalVisiblity = 57, AvatarInfo = 118,
    UnitApplyDamage = 23, NpcDie = 34, BarrackSpawnUnit = 49, BasicAttack = 53, OnLeaveVisiblity = 56, OnLeaveLocalVisiblity = 58,
    EndGame = 14, ClientFinished = 17, DampenerSwitchStates = 65, HeroReincarnate = 107, OnReplication = 164, OnReplicationAcc = 165,
    BuyItemReq = 41, BuyItemAns = 42, RemoveItemReq = 43, RemoveItemAns = 44, SwapItemReq = 45, SwapItemAns = 46,
    PlayAnimation = 9, PlayEmoteC2S = 10, PlayEmoteS2C = 11, MapPingC2S = 25, MapPingS2C = 26, UpgradeSpellReq = 18, UpgradeSpellAns = 19, CreateEffects = 21, KillEffect = 22, UnitAddGold = 27, UnitAddExp = 28, MessageToClient = 30, SpawnPet = 32,
    SetCooldown = 33, CastSpellReq = 35, CastSpellAns = 36, BuffAdd = 37, BuffReplace = 38, BuffRemove = 39, LevelUp = 47, InstantStopAttack = 48,
    ApplyHeal = 62, MissileReplication = 63, BuffUpdateCount = 115, SpawnMinion = 122, FaceDirection = 128, DestroyClientMissile = 137, WaypointGroupWithSpeed = 157,
    ChangeSlotSpellType = 168,
    StopAnimation = 123, ChangeCharacterData = 125, PopCharacterData = 126, FadePush = 172, FadePop = 173,
    TurretAim = 69, HeroAim = 70, BuildingDie = 108, CameraBehavior = 129, ChainTargets = 138,
    RemovePerceptionBubble = 119, AddUnitPerceptionBubble = 120, AddPosPerceptionBubble = 121,
    AwayWarning = 181,
    SendCamera = 59, SendCameraAck = 145, LockCamera = 60, SendSelectedObjId = 61, OnEvent = 143,
}

/// <summary>Channels of the 2009 client. Everything the game sends goes on Broadcast; the loading screen roster has its own.</summary>
internal enum Channel : byte { Default = 0, ToServer = 1, Clock = 2, Broadcast = 3, Unreliable = 4, Chat = 5, Roster = 6 }

/// <summary>Writes the fields of a packet in order. A game packet starts with its number, three unused bytes and the object it is about.</summary>
internal sealed class Packet
{
    private readonly MemoryStream _data = new();

    public Packet() { }
    public Packet(PacketId id, uint from = 0) => U8((byte)id).Zero(3).U32(from);

    public Packet U8(int value) { _data.WriteByte((byte)value); return this; }
    public Packet I16(int value) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteInt16LittleEndian(b, (short)value); _data.Write(b); return this; }
    public Packet U32(uint value) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, value); _data.Write(b); return this; }
    public Packet I32(int value) => U32((uint)value);
    public Packet I64(long value) { Span<byte> b = stackalloc byte[8]; BinaryPrimitives.WriteInt64LittleEndian(b, value); _data.Write(b); return this; }
    public Packet F32(float value) => U32(BitConverter.SingleToUInt32Bits(value));
    public Packet Zero(int count) { for (var i = 0; i < count; i++) _data.WriteByte(0); return this; }
    public Packet Bytes(ReadOnlySpan<byte> value) { _data.Write(value); return this; }

    /// <summary>A text in a field of fixed size, always ended by a zero.</summary>
    public Packet Text(string value, int size)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        var length = Math.Min(bytes.Length, size - 1);
        _data.Write(bytes, 0, length);
        return Zero(size - length);
    }

    public byte[] ToArray() => _data.ToArray();
}
