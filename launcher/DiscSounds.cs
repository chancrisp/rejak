using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ReJak.Launcher;

/// <summary>
/// Renders the four launcher sounds from the sound bank on the player's own disc. Follows
/// launcher/prepare_sounds.py, which explains the formats and the choice of sounds.
/// </summary>
internal static partial class DiscSounds
{
    private const int SampleRate = 48000;
    private const int TickSamples = 200; // The sound driver ticks 240 times a second.

    // Name in the launcher, name on the disc, target loudness and highest peak in dB.
    private static readonly (string File, string Sound, double Loudness, double Peak)[] Cues =
    [
        ("move", "cursor-up-down", -28, -14),
        ("confirm", "start-options", -26, -13),
        ("back", "cursor-options", -27, -14),
        ("adjust", "cursor-l-r", -28, -14),
    ];

    private static readonly int[] Pitches =
    [
        0x8000, 0x879C, 0x8FAC, 0x9837, 0xA145, 0xAADC, 0xB504, 0xBFC8, 0xCB2F, 0xD744, 0xE411, 0xF1A1,
        0x8000, 0x800E, 0x801D, 0x802C, 0x803B, 0x804A, 0x8058, 0x8067, 0x8076, 0x8085, 0x8094, 0x80A3,
        0x80B1, 0x80C0, 0x80CF, 0x80DE, 0x80ED, 0x80FC, 0x810B, 0x811A, 0x8129, 0x8138, 0x8146, 0x8155,
        0x8164, 0x8173, 0x8182, 0x8191, 0x81A0, 0x81AF, 0x81BE, 0x81CD, 0x81DC, 0x81EB, 0x81FA, 0x8209,
        0x8218, 0x8227, 0x8236, 0x8245, 0x8254, 0x8263, 0x8272, 0x8282, 0x8291, 0x82A0, 0x82AF, 0x82BE,
        0x82CD, 0x82DC, 0x82EB, 0x82FA, 0x830A, 0x8319, 0x8328, 0x8337, 0x8346, 0x8355, 0x8364, 0x8374,
        0x8383, 0x8392, 0x83A1, 0x83B0, 0x83C0, 0x83CF, 0x83DE, 0x83ED, 0x83FD, 0x840C, 0x841B, 0x842A,
        0x843A, 0x8449, 0x8458, 0x8468, 0x8477, 0x8486, 0x8495, 0x84A5, 0x84B4, 0x84C3, 0x84D3, 0x84E2,
        0x84F1, 0x8501, 0x8510, 0x8520, 0x852F, 0x853E, 0x854E, 0x855D, 0x856D, 0x857C, 0x858B, 0x859B,
        0x85AA, 0x85BA, 0x85C9, 0x85D9, 0x85E8, 0x85F8, 0x8607, 0x8617, 0x8626, 0x8636, 0x8645, 0x8655,
        0x8664, 0x8674, 0x8683, 0x8693, 0x86A2, 0x86B2, 0x86C1, 0x86D1, 0x86E0, 0x86F0, 0x8700, 0x870F,
        0x871F, 0x872E, 0x873E, 0x874E, 0x875D, 0x876D, 0x877D, 0x878C,
    ];

    private static readonly (int First, int Second)[] Predictors = [(0, 0), (60, 0), (115, -52), (98, -55), (122, -60)];

    [GeneratedRegex(@"-?0x[0-9A-Fa-f]+")]
    private static partial Regex Hex();

    // The game's own table, embedded from game/sound/common/interp_table.inc.
    private static readonly Lazy<int[]> Interpolation = new(() =>
    {
        using var stream = typeof(DiscSounds).Assembly.GetManifestResourceStream("interp_table.inc")
            ?? throw new InvalidDataException("The sound interpolation table is missing.");
        var values = Hex().Matches(new StreamReader(stream).ReadToEnd()).Select(m =>
        {
            bool negative = m.Value[0] == '-';
            int value = int.Parse(m.Value.AsSpan(negative ? 3 : 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            return negative ? -value : value;
        }).ToArray();
        return values.Length == 1024 ? values : throw new InvalidDataException("The sound interpolation table is damaged.");
    });

    private sealed record Bank(Dictionary<string, int> Sounds, byte[] Data, byte[] Samples, uint Version, int FirstSound,
        int FirstGrain, int GrainData);

    public static void Write(string bankFile, string folder, bool overwrite)
    {
        var bank = Parse(File.ReadAllBytes(bankFile));
        Directory.CreateDirectory(folder);
        foreach (var (name, sound, loudness, peak) in Cues)
        {
            var file = Path.Combine(folder, name + ".wav");
            if (!overwrite && File.Exists(file)) continue;
            if (!bank.Sounds.TryGetValue(sound, out int id))
                throw new InvalidDataException($"The sound {sound} is missing from {bankFile}");
            var wave = Wave(Level(Render(bank, id), loudness, peak));
            File.WriteAllBytes(file + ".tmp", wave);
            File.Move(file + ".tmp", file, overwrite: true);
        }
    }

    private static int Int(byte[] data, int at) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at));

    private static string Name(byte[] data, int at) => Encoding.ASCII.GetString(data, at, 16).Split('\0')[0];

    private static Bank Parse(byte[] data)
    {
        if (data.Length < 24 || Name(data, 0) is not ("common" or "commonj"))
            throw new InvalidDataException("This isn't Jak 1's common sound bank.");
        int count = Int(data, 20);
        var sounds = new Dictionary<string, int>();
        for (int i = 0; i < count; i++)
            if (Name(data, 24 + i * 20) is { Length: > 0 } name)
                sounds.TryAdd(name, i);

        int start = (count == 101 ? 1 : 10) * 2048;
        if (Int(data, start) is not (1 or 3) || Int(data, start + 4) < 2)
            throw new InvalidDataException("Unexpected sound bank layout.");
        byte[] Chunk(int i)
        {
            int from = start + Int(data, start + 8 + i * 8);
            return data[from..Math.Min(data.Length, from + Int(data, start + 12 + i * 8))];
        }
        var bank = Chunk(0);
        if (!bank.AsSpan(0, 4).SequenceEqual("SBlk"u8) || BinaryPrimitives.ReadInt16LittleEndian(bank.AsSpan(22)) != count)
            throw new InvalidDataException("Unexpected sound bank contents.");
        uint version = (uint)Int(bank, 4);
        return new(sounds, bank, Chunk(1), version, Int(bank, 28), Int(bank, 32), version >= 2 ? Int(bank, 52) : 0);
    }

    /// <summary>The driver's PS1Note2Pitch and sceSdNote2Pitch, for middle C.</summary>
    private static int Pitch(int centreNote, int centreFine)
    {
        bool ps1 = centreNote >= 0;
        int fine = centreFine & 0xFF, carry = fine / 128;
        int note = 60 + carry - Math.Abs(centreNote);
        int third = note / 6 - (note < 0 ? 1 : 0);
        int low = fine - carry * 128;
        int octave = note < 0 ? -1 : 0;
        if (third < 0) third--;
        octave = third / 2 - octave;
        int shift = octave - 2, high = note - octave * 12;
        if (high < 0 || high == 0 && low < 0)
        {
            high += 12;
            shift = octave - 3;
        }
        if (low < 0)
        {
            high = high - 1 + carry;
            low += (carry + 1) * 128;
        }
        long pitch = (long)Pitches[high] * Pitches[low + 12] / 0x10000;
        if (shift < 0) pitch = (pitch + (1 << (-shift - 1))) >> -shift;
        if (ps1) pitch = 44100 * (pitch & 0xFFFF) / 48000;
        return (int)(pitch & 0xFFFF);
    }

    private static List<int> Decode(byte[] samples, int at)
    {
        var decoded = new List<int>();
        int last = 0, before = 0;
        for (; at + 16 <= samples.Length; at += 16)
        {
            int shift = samples[at] & 15, filter = samples[at] >> 4 & 7;
            var (first, second) = filter < Predictors.Length ? Predictors[filter] : (0, 0);
            for (int i = 2; i < 16; i++)
                foreach (int nibble in new[] { samples[at + i] & 15, samples[at + i] >> 4 })
                {
                    int value = ((short)(nibble << 12) >> shift) + (first * last >> 6) + (second * before >> 6);
                    value = Math.Clamp(value, short.MinValue, short.MaxValue);
                    (before, last) = (last, value);
                    decoded.Add(value);
                }
            if ((samples[at + 1] & 1) != 0) break;
        }
        return decoded;
    }

    private static List<double> Resample(List<int> raw, int pitch)
    {
        var result = new List<double>();
        if (raw.Count == 0 || pitch <= 0) return result;
        var table = Interpolation.Value;
        int step = Math.Min(pitch, 0x3FFF);
        int[] padded = [0, 0, .. raw, 0, 0, 0, 0];
        for (int at = 0, counter = 0; at < raw.Count + 2;)
        {
            int row = (counter & 0x0FF0) >> 4, sum = 0;
            for (int k = 0; k < 4; k++)
                sum += padded[at + k] * table[row * 4 + k] >> 15;
            result.Add(sum);
            counter += step;
            at += counter >> 12;
            counter &= 0xFFF;
        }
        return result;
    }

    private static double[] Render(Bank bank, int id)
    {
        int at = bank.FirstSound + id * 12;
        var data = bank.Data;
        double volume = Math.Max((int)(sbyte)data[at], 0) / 127.0;
        int grains = (sbyte)data[at + 4], grain = bank.FirstGrain + Int(data, at + 8);
        var mix = new List<double>();
        for (int i = 0; i < grains; i++)
        {
            int kind = Int(data, grain), delay = Int(data, grain + 4), tone = grain + 8;
            if (bank.Version < 2)
                grain += 0x28;
            else
            {
                grain += 8;
                tone = bank.GrainData + (kind & 0xFFFFFF);
                kind = (int)((uint)kind >> 24);
            }
            const int spuNoise = 8;
            if (kind is not (1 or 9) || (data[tone + 14] & spuNoise) != 0) continue; // Only sampled tones.
            var voice = Resample(Decode(bank.Samples, Int(data, tone + 16)), Pitch((sbyte)data[tone + 2], (sbyte)data[tone + 3]));
            double gain = Math.Pow(volume * (Math.Max((int)(sbyte)data[tone + 1], 0) / 127.0), 2);
            int offset = Math.Max(delay, 0) * TickSamples;
            while (mix.Count < offset + voice.Count) mix.Add(0);
            for (int k = 0; k < voice.Count; k++) mix[offset + k] += voice[k] * gain;
        }
        return [.. mix];
    }

    /// <summary>Removes any offset, fades the ends so they can't click, and sets a quiet, even loudness.</summary>
    private static short[] Level(double[] signal, double loudness, double highest)
    {
        if (signal.Length == 0) throw new InvalidDataException("A launcher sound is empty.");
        double offset = 0;
        foreach (double value in signal) offset += value;
        offset /= signal.Length;
        var centred = Array.ConvertAll(signal, value => value - offset);
        int fadeIn = Math.Min((int)(SampleRate * .0015), signal.Length / 8), fadeOut = Math.Min((int)(SampleRate * .008), signal.Length / 4);
        for (int i = 0; i < fadeIn; i++) centred[i] *= .5 * (1 - Math.Cos(Math.PI * i / fadeIn));
        for (int i = 0; i < fadeOut; i++) centred[^(i + 1)] *= .5 * (1 - Math.Cos(Math.PI * i / fadeOut));

        double peak = centred.Max(Math.Abs);
        if (peak <= 0) throw new InvalidDataException("A launcher sound is silent.");
        // Measure the part above -40 dB, so a long tail doesn't make a sound louder.
        double sum = 0;
        int active = 0;
        foreach (double value in centred)
            if (Math.Abs(value) >= peak * .01)
            {
                sum += value * value;
                active++;
            }
        double scale = Math.Min(32768 * Math.Pow(10, loudness / 20) / Math.Sqrt(sum / active), 32768 * Math.Pow(10, highest / 20) / peak);
        return Array.ConvertAll(centred, value => (short)Math.Clamp(Math.Round(value * scale), short.MinValue, short.MaxValue));
    }

    private static byte[] Wave(short[] samples)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        int bytes = samples.Length * 2;
        writer.Write("RIFF"u8);
        writer.Write(36 + bytes);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1); // PCM
        writer.Write((short)1); // Mono
        writer.Write(SampleRate);
        writer.Write(SampleRate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(bytes);
        foreach (short sample in samples) writer.Write(sample);
        writer.Flush();
        return stream.ToArray();
    }
}
