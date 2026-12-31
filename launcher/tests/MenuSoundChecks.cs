using ReJak.Launcher;
using Cue = ReJak.Launcher.MenuSounds.Cue;

// Exercise the actual mixer without opening an audio device or using game assets.
if (!File.Exists("launcher/MenuSounds.cs"))
    throw new InvalidOperationException("Run from the repository root.");
var root = Path.GetFullPath($"out/menu-sound-checks-{Guid.NewGuid():N}");
var dir = Directory.CreateDirectory(Path.Combine(root, "out", "launcher", "sounds"));
const int Frames = MenuSounds.BufferFrames;
var output = new short[Frames * 2];
int checks = 0;
void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
    checks++;
}

using (var missing = new MenuSounds(Path.Combine(root, "out", "launcher")))
{
    Check(!missing.EnqueueVoice(Cue.Move, 100, false), "Missing clips must be silent.");
    Array.Fill(output, (short)123);
    Check(!missing.MixBlock(output) && output.All(s => s == 0), "Empty block retained old audio.");
}

// A mid-block ending makes stale frames visible. The peak is similar to the launcher cues.
var samples = new short[Frames * 11 + 13];
for (int i = 0; i < samples.Length; i++)
    samples[i] = (short)(6200 * Math.Min(192, Math.Min(i, samples.Length - 1 - i)) / 192);
foreach (var cue in Enum.GetValues<Cue>())
    WriteMono(Path.Combine(dir.FullName, cue.ToString().ToLowerInvariant() + ".wav"), samples);

// WinMM returned headers in batches up to 50 ms apart on the affected PC. Exercise
// the launcher's actual fill path with a simulated delay, without changing system audio.
using (var sound = new MenuSounds(Path.Combine(root, "out", "launcher")))
{
    var buffers = Enumerable.Range(0, MenuSounds.BufferCount).Select(_ => new short[Frames * 2]).ToArray();
    var inFlight = new bool[buffers.Length];
    var ready = new int[buffers.Length];
    sound.EnqueueVoice(Cue.Confirm, 100, false);
    int queued = sound.FillFreeBuffers(buffers, inFlight, ready);
    int consumed = 48000 * 50 / 1000 / Frames;
    Check(queued > consumed, "Playback queue ran dry before the next completion batch.");
    for (int i = consumed; i < queued; i++) inFlight[ready[i]] = true;
    int refill = sound.FillFreeBuffers(buffers, inFlight, ready);
    Check(refill > 0, "No refill after a batch of completions.");
    int cursor = queued * Frames;
    for (int i = 0; i < refill; i++)
    {
        int slot = ready[i];
        Check(!inFlight[slot], "Reused a buffer still owned by Windows.");
        inFlight[slot] = true;
        for (int f = 0; f < Frames; f++, cursor++)
            if (buffers[slot][2 * f] != (cursor < samples.Length ? samples[cursor] / 4 : 0))
                throw new InvalidOperationException("Discontinuity after batched completions.");
    }
    Check(cursor >= samples.Length, "Last frames missing from the refill.");
}

foreach (var cue in Enum.GetValues<Cue>())
{
    using var sound = new MenuSounds(Path.Combine(root, "out", "launcher"));
    Check(sound.ClipFrameCount(cue) == samples.Length, $"Unexpected {cue} length.");
    // A busy UI can deliver multiple triggers before the worker has mixed its first block.
    // They must sound like one cue, even if their timestamps are further apart than debounce.
    for (int i = 0; i < 8; i++)
        sound.EnqueueVoice(cue, 100 + i * 30, false);
    for (int start = 0; start < samples.Length; start += Frames)
    {
        Check(sound.MixBlock(output), $"Early end of {cue}.");
        for (int f = 0; f < Frames; ++f)
        {
            int expected = start + f < samples.Length ? samples[start + f] / 4 : 0;
            if (output[2 * f] != expected || output[2 * f + 1] != expected)
                throw new InvalidOperationException($"{cue} frame {start + f} changed or stacked.");
        }
    }
    Check(!sound.MixBlock(output) && output.All(s => s == 0), $"Stale {cue} after end.");
}

using (var sound = new MenuSounds(Path.Combine(root, "out", "launcher")))
{
    Check(sound.EnqueueVoice(Cue.Move, 100, false), "First move dropped.");
    Check(!sound.EnqueueVoice(Cue.Move, 110, false), "Debounce missed.");
    Check(sound.EnqueueVoice(Cue.Confirm, 110, false), "Distinct cue dropped.");
    Check(sound.MixBlock(output) && output[^1] == 3100, "Distinct cues should overlap.");
    Check(sound.EnqueueVoice(Cue.Move, 130, false), "Started cue blocked a later move.");
    Check(sound.MixBlock(output) && output[^1] == 4650, "Later move missing.");
    for (int i = 0; i < 48; i++)
    {
        int last = output[^1];
        Check(sound.EnqueueVoice(Cue.Confirm, 160 + i * 30, false), "No free voice.");
        Check(sound.MixBlock(output), "Dropped block under rapid input.");
        Check(output[0] == last, "Abrupt cutoff at a block boundary.");
        Check(output.All(s => s >= 0 && s <= 6200), "Overlapping cues exceeded headroom.");
    }
    sound.Dispose();
    Check(!sound.EnqueueVoice(Cue.Back, 2000, false), "Disposed mixer accepted input.");
}
// The sound hardware stays ready during use, then may sleep so the PC can too.
using (var sound = new MenuSounds(Path.Combine(root, "out", "launcher")))
{
    Check(sound.ReadyFor(100) == 0, "Kept the hardware awake before any use.");
    sound.Stay(100, false);
    sound.Stay(5100, false);
    Check(sound.ReadyFor(5100) == MenuSounds.RestMs, "Later input must extend the time.");
    Check(sound.ReadyFor(5100 + MenuSounds.RestMs) == 0, "Kept the hardware awake after use.");
    sound.Stay(500000, false);
    sound.Rest();
    Check(sound.ReadyFor(500001) == 0, "Kept the hardware awake in the background.");
}
Console.WriteLine($"Passed {checks} silent menu sound checks.");

static void WriteMono(string path, short[] data)
{
    using var w = new BinaryWriter(File.Open(path, FileMode.CreateNew));
    int bytes = data.Length * sizeof(short);
    w.Write("RIFF"u8);
    w.Write(36 + bytes);
    w.Write("WAVEfmt "u8);
    w.Write(16);
    w.Write((ushort)1);
    w.Write((ushort)1);
    w.Write(48000);
    w.Write(96000);
    w.Write((ushort)2);
    w.Write((ushort)16);
    w.Write("data"u8);
    w.Write(bytes);
    foreach (short sample in data) w.Write(sample);
}
