using System.IO;
using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;

namespace ReJak.Launcher;

// game/kernel/common/kmemcard.cpp stores two alternating banks for each slot.
// Never use a progress number from the card preview until both headers and the
// body are checked. A stale or incomplete bank must not win by timestamp.
internal sealed class CampaignBank
{
    const int Header = 1024, TagStart = 80;
    const uint Magic = 0x12345678;
    internal static int Size(GameTitle game) => 2 * Header + (game switch
    {
        GameTitle.Jak1 => 0x10000, GameTitle.Jak2 => 0x20000, GameTitle.Jak3 => 0x1e000,
        _ => throw new ArgumentOutOfRangeException(nameof(game))
    });

    public GameTitle Game { get; }
    public uint Revision { get; }
    public float Percent { get; }
    public string Checkpoint { get; }
    public bool NewGame { get; }
    public int Orbs { get; }
    public int Flies { get; }
    public int Cells { get; }
    public int Gems { get; }
    internal readonly record struct Tag(int Count, int Width, byte[] Bytes)
    {
        public ReadOnlySpan<byte> Data => Bytes.AsSpan(16);
        public float Value => ReadSingleLittleEndian(Bytes);
    }
    internal readonly Dictionary<int, Tag> Tags = [];

    static void Require(bool condition)
    {
        if (!condition) throw new InvalidDataException("The save is incomplete or incompatible.");
    }

    public CampaignBank(GameTitle game, ReadOnlySpan<byte> raw)
    {
        Game = game;
        Require(raw.Length == Size(game));
        var body = raw[Header..^Header];
        var footer = raw[^Header..];
        Revision = ReadUInt32LittleEndian(raw);
        Require(raw[..76].SequenceEqual(footer[..76]) && Revision != 0 &&
            ReadUInt32LittleEndian(raw[8..]) == Magic &&
            ReadUInt32LittleEndian(raw[(Header - 4)..]) == Revision &&
            ReadUInt32LittleEndian(footer[^4..]) == Revision);
        uint check = 0;
        for (int i = 0; i < body.Length; i += 4)
            check = (check << 1) ^ ((check >> 31) == 0 ? 0 : uint.MaxValue) ^ ReadUInt32LittleEndian(body[i..]) ^ Magic;
        Require((check ^ 0xedd1e666) == ReadUInt32LittleEndian(raw[4..]));
        int version = game == GameTitle.Jak1 ? 1 : game == GameTitle.Jak2 ? 3 : 4;
        Require(ReadInt32LittleEndian(body[4..]) == version && raw[12..76].SequenceEqual(body[16..80]));
        int length = ReadInt32LittleEndian(body[12..]);
        Require(length > 0 && length <= body.Length - TagStart && length % 16 == 0);
        // GOAL stores scalar values in the first eight bytes. Arrays follow
        // the tag header and end on a 16-byte boundary.
        var tail = body.Slice(TagStart, length);
        while (!tail.IsEmpty)
        {
            int n = ReadInt32LittleEndian(tail[8..]), width = ReadUInt16LittleEndian(tail[12..]);
            int id = ReadUInt16LittleEndian(tail[14..]);
            Require(n >= 0 && (n == 0 || width > 0) && (long)n * width <= tail.Length - 16);
            int used = 16 + n * width;
            // Two reserved empty tags occur in Jak II and Jak 3.
            if (id != 0) Require(Tags.TryAdd(id, new(n, width, tail[..used].ToArray())));
            else Require(used == 16);
            tail = tail[((used + 15) & ~15)..];
        }
        Require(Tags.TryGetValue(100, out var name) && name.Data.SequenceEqual("save\0"u8));
        Require(Tags.TryGetValue(200, out var start) && start.Width == 1 && start.Count is > 1 and <= 128 &&
                start.Data[^1] == 0 && !start.Data[..^1].Contains((byte)0));
        Checkpoint = Encoding.ASCII.GetString(start.Data[..^1]);
        Require(Checkpoint.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'));
        NewGame = ReadInt32LittleEndian(body[44..]) != 0;
        bool first = game == GameTitle.Jak1;
        Percent = ReadSingleLittleEndian(body[(first ? 32 : 28)..]);
        Require(float.IsFinite(Percent) && Percent is >= 0 and <= 200);
        Orbs = Count(first ? 203 : 209);
        Flies = first ? Count(205) : 0;
        Cells = first ? Count(206) : 0;
        Gems = first ? 0 : Count(219);
        Require(Tags.TryGetValue(300, out var tasks) && tasks.Width == 16 &&
                tasks.Count == (first ? 116 : game == GameTitle.Jak2 ? 110 : 138) &&
                Tags.TryGetValue(301, out var entities) && entities.Width == 16);
        if (first) Require(Tags.TryGetValue(204, out var orbs) && orbs.Count == 32 && orbs.Width == 1);
        else
        {
            int nodes = game == GameTitle.Jak2 ? 324 : 410;
            foreach (var (id, width) in new[] { (420, 64), (306, 1), (418, 2) })
                Require(Tags.TryGetValue(id, out var data) && data.Width == width && data.Count == nodes);
        }
        if (NewGame) Orbs = Cells = Flies = Gems = 0;
    }

    int Count(int id)
    {
        Require(Tags.TryGetValue(id, out var tag) && tag.Count == 0 && tag.Width == 0);
        float value = tag.Value;
        Require(value is >= 0 and <= 1000000 && (int)value == value);
        return (int)value;
    }

    // The native loader copies arrays into fields on game-info. Only accept
    // the shapes used by this build for an import. Atlas reading is read-only
    // and can still display progress on a card with extra data.
    internal void CheckImportLayout()
    {
        int tasks = Tags[300].Count;
        Dictionary<int, (int Count, int Width)> arrays = new()
        {
            [100] = (5,1), [200] = (Checkpoint.Length+1,1), [300] = (tasks,16),
            [301] = (Tags[301].Count,16), [305]=(32,1), [409]=(tasks,8), [410]=(32,8), [414]=(32,8)
        };
        if (Game == GameTitle.Jak1)
        {
            arrays[204]=(32,1);
            arrays[303]=(25,32);
            arrays[304]=(512,1);
            arrays[411]=(32,1);
        }
        else
        {
            bool third = Game == GameTitle.Jak3;
            int nodes = third ? 410 : 324;
            for (int id=101; id<=108; id++) arrays[id]=(2,8);
            arrays[216]=(4,4);
            arrays[221]=(third ? 144 : 152,4);
            arrays[306]=(nodes,1);
            arrays[307]=(third ? 1460 : 1860,2);
            if (!third)
            {
                // Jak II records the compressed fog-of-war mask, even when
                // the player has not uncovered any streets yet.
                Require(Tags.TryGetValue(308,out var map) && map.Count <= 0x8000);
                arrays[308]=(map.Count,1);
                arrays[309]=(20,4);
            }
            arrays[415]=(tasks,8);
            arrays[416]=arrays[417]=arrays[418]=(nodes,2);
            arrays[419]=(nodes,8);
            arrays[420]=(nodes,64);
            if (third)
            {
                arrays[227]=(5,1);
                arrays[425]=(8,4);
            }
            for (int i=0; i<nodes; i++) Require(Tags[420].Data.Slice(i*64,64).Contains((byte)0));
        }
        foreach (var (id,shape) in arrays)
            Require(Tags.TryGetValue(id, out var tag) && (tag.Count,tag.Width)==shape);
        foreach (var (id,tag) in Tags)
            Require(arrays.ContainsKey(id) || tag.Count == 0 && tag.Width == 0);
    }
}
