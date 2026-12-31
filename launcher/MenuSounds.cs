using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace ReJak.Launcher;

// Quiet, low-latency Windows playback for locally generated Jak 1 menu cues.
// Loads PCM WAV clips into memory from the sounds folder and software-mixes overlapping cues
// through an on-demand winmm waveOut stream that closes automatically when idle.
// Sound hardware falls asleep after about ten quiet seconds and then swallows most of the next
// cue, so a second stream loops silence while someone is using the launcher.
// Never modifies Windows system/app volume or mute state, and degrades to silent no-ops if
// assets are missing, invalid, or no audio output device is available.
public sealed class MenuSounds : IDisposable
{
    private const int SampleRate = 48000;
    private const int OutputChannels = 2;
    internal const int BufferFrames = 480; // 10 ms per buffer @ 48 kHz
    private const int BufferSamples = BufferFrames * OutputChannels;
    internal const int BufferCount = 8; // 80 ms queue: WinMM completions can arrive 36-50 ms apart
    private const int MaxActiveVoices = 4; // Superseded voices fade out on top of these
    private const int MaxVoices = MaxActiveVoices * 2;
    private const int FadeOutFrames = 192; // 4 ms click-free voice replacement ramp
    private const int Quieter = 4; // The disc's own level is loud next to other programs
    private const int RepeatDebounceMs = 25;
    private const int IdleCloseMs = 5000; // Avoids restarting the device for each cue
    private const int StalledDeviceMs = 1000;
    internal const int RestMs = 120000; // Then stop, because an open stream keeps the PC from sleeping
    private const int MaxClipBytes = 8 * 1024 * 1024;

    private const uint WaveMapper = unchecked((uint)-1);
    private const uint CallbackEvent = 0x00050000u;
    private const uint WhdrDone = 0x00000001u;
    private const uint WhdrPrepared = 0x00000002u;
    private const uint WhdrLoop = 0x00000004u | 0x00000008u; // First and last block of the loop

    internal enum Cue
    {
        Move = 0,
        Confirm = 1,
        Back = 2,
        Adjust = 3,
    }

    private struct Voice
    {
        public Cue Cue;
        public short[]? Samples; // Interleaved stereo 48 kHz PCM
        public int FramePos;
        public int FadeRemaining; // > 0 when smoothly fading out a superseded voice
        public long Sequence; // Trigger order; clock ticks are too coarse to order bursts
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct WaveFormatEx
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct WaveHdr
    {
        public IntPtr Data;
        public uint BufferLength;
        public uint BytesRecorded;
        public IntPtr User;
        public uint Flags;
        public uint Loops;
        public IntPtr Next;
        public IntPtr Reserved;
    }

    [DllImport("winmm.dll")]
    private static extern uint waveOutOpen(
        out IntPtr handle,
        uint deviceId,
        ref WaveFormatEx format,
        IntPtr callback,
        IntPtr instance,
        uint flags);

    [DllImport("winmm.dll")]
    private static extern uint waveOutPrepareHeader(IntPtr handle, IntPtr header, uint size);

    [DllImport("winmm.dll")]
    private static extern uint waveOutUnprepareHeader(IntPtr handle, IntPtr header, uint size);

    [DllImport("winmm.dll")]
    private static extern uint waveOutWrite(IntPtr handle, IntPtr header, uint size);

    [DllImport("winmm.dll")]
    private static extern uint waveOutReset(IntPtr handle);

    [DllImport("winmm.dll")]
    private static extern uint waveOutClose(IntPtr handle);

    private readonly object gate = new();
    private readonly short[]?[] clips = new short[]?[4];
    private readonly Voice[] voices = new Voice[MaxVoices];
    private readonly long[] lastCueTick = new long[4];
    private readonly int[] mixScratch = new int[BufferSamples];
    private readonly AutoResetEvent wake = new(false);
    private readonly AutoResetEvent waveEvent = new(false);

    private long nextSequence;
    private long restAt; // 0 while the sound hardware may sleep
    private Thread? worker;
    private bool disposed;

    public MenuSounds(string art)
    {
        var dir = Path.Combine(art, "sounds");
        if (!Directory.Exists(dir)) return;

        clips[(int)Cue.Move] = LoadWave(Path.Combine(dir, "move.wav"));
        clips[(int)Cue.Confirm] = LoadWave(Path.Combine(dir, "confirm.wav"));
        clips[(int)Cue.Back] = LoadWave(Path.Combine(dir, "back.wav"));
        clips[(int)Cue.Adjust] = LoadWave(Path.Combine(dir, "adjust.wav"));
    }

    internal bool HasClip(Cue cue) => clips[(int)cue] is not null;
    internal int ClipFrameCount(Cue cue) => (clips[(int)cue]?.Length ?? 0) / OutputChannels;

    public void Move() => Trigger(Cue.Move);
    public void Confirm() => Trigger(Cue.Confirm);
    public void Back() => Trigger(Cue.Back);
    public void Adjust() => Trigger(Cue.Adjust);

    /// <summary>Someone is using the launcher. Keeps the sound hardware ready for the next cue.</summary>
    public void Stay() => Stay(Environment.TickCount64, startWorker: true);

    internal void Stay(long nowTick, bool startWorker)
    {
        lock (gate)
        {
            if (disposed || Array.TrueForAll(clips, clip => clip is null)) return;
            bool resting = restAt == 0;
            restAt = nowTick + RestMs;
            if (resting && startWorker) StartWorker();
        }
    }

    /// <summary>The launcher is in the background.</summary>
    public void Rest()
    {
        lock (gate)
        {
            if (disposed || restAt == 0) return;
            restAt = 0;
            wake.Set();
        }
    }

    // Milliseconds left to keep the hardware ready.
    internal int ReadyFor(long nowTick)
    {
        lock (gate)
        {
            if (restAt <= nowTick) restAt = 0;
            return restAt == 0 ? 0 : (int)(restAt - nowTick);
        }
    }

    private void Trigger(Cue cue)
    {
        EnqueueVoice(cue, Environment.TickCount64, startWorker: true);
    }

    internal bool EnqueueVoice(Cue cue, long nowTick, bool startWorker)
    {
        var clip = clips[(int)cue];
        if (clip is null || clip.Length == 0) return false;

        lock (gate)
        {
            if (disposed) return false;

            // Prevent double-fire bursts on rapid Move/Adjust repeats without delaying Confirm/Back.
            if (cue is Cue.Move or Cue.Adjust)
            {
                long prev = lastCueTick[(int)cue];
                if (prev != 0 && nowTick - prev < RepeatDebounceMs)
                    return false;
            }
            lastCueTick[(int)cue] = nowTick;

            // Several inputs may arrive while WinMM owns every buffer. Starting the same
            // clip twice at exactly the same sample would only make it louder.
            int slot = -1;
            for (int i = 0; i < voices.Length; i++)
            {
                ref readonly var v = ref voices[i];
                if (v.Samples is null)
                {
                    if (slot < 0) slot = i;
                }
                else if (v.Cue == cue && v.FramePos == 0 && v.FadeRemaining == 0)
                    return true;
            }
            if (slot < 0) return false;

            // Retire old voices over the next 4 ms instead of cutting off their waveform.
            if (cue is Cue.Move or Cue.Adjust)
                FadeOldestAtLimit(cue, 2);
            FadeOldestAtLimit(null, MaxActiveVoices);
            voices[slot] = new Voice { Cue = cue, Samples = clip, Sequence = nextSequence++ };

            if (startWorker) StartWorker();
            return true;
        }
    }

    // Caller holds gate.
    private void StartWorker()
    {
        if (worker is null)
        {
            worker = new Thread(MixerLoop)
            {
                IsBackground = true,
                Name = "ReJak.MenuSounds",
                Priority = ThreadPriority.AboveNormal,
            };
            worker.Start();
        }
        wake.Set();
    }

    // Caller holds gate.
    private void FadeOldestAtLimit(Cue? cue, int limit)
    {
        int count = 0;
        int oldest = -1;
        for (int i = 0; i < voices.Length; i++)
        {
            if (voices[i].Samples is null || voices[i].FadeRemaining > 0) continue;
            if (cue is not null && voices[i].Cue != cue) continue;
            count++;
            if (oldest < 0 || voices[i].Sequence < voices[oldest].Sequence)
                oldest = i;
        }
        if (count >= limit)
            voices[oldest].FadeRemaining = FadeOutFrames;
    }

    internal bool MixBlock(short[] destination)
    {
        if (destination.Length < BufferSamples)
            throw new ArgumentException($"Destination buffer must hold at least {BufferSamples} samples.", nameof(destination));

        bool hadAudio = false;
        Array.Clear(mixScratch, 0, BufferSamples);

        lock (gate)
        {
            for (int v = 0; v < voices.Length; v++)
            {
                var samples = voices[v].Samples;
                if (samples is null) continue;

                int totalFrames = samples.Length / OutputChannels;
                int pos = voices[v].FramePos;
                if (pos >= totalFrames)
                {
                    voices[v].Samples = null;
                    continue;
                }

                hadAudio = true;
                int framesToMix = Math.Min(BufferFrames, totalFrames - pos);
                int fade = voices[v].FadeRemaining;

                if (fade > 0)
                {
                    int fadeCount = Math.Min(framesToMix, fade);
                    for (int f = 0; f < fadeCount; f++)
                    {
                        int num = fade - f;
                        int srcIdx = (pos + f) * OutputChannels;
                        int dstIdx = f * OutputChannels;
                        mixScratch[dstIdx] += samples[srcIdx] * num / FadeOutFrames;
                        mixScratch[dstIdx + 1] += samples[srcIdx + 1] * num / FadeOutFrames;
                    }
                    pos += fadeCount;
                    fade -= fadeCount;
                    voices[v].FramePos = pos;
                    voices[v].FadeRemaining = fade;
                    if (fade <= 0 || pos >= totalFrames)
                        voices[v].Samples = null;
                }
                else
                {
                    int srcBase = pos * OutputChannels;
                    int count = framesToMix * OutputChannels;
                    for (int i = 0; i < count; i++)
                        mixScratch[i] += samples[srcBase + i];
                    pos += framesToMix;
                    voices[v].FramePos = pos;
                    if (pos >= totalFrames)
                        voices[v].Samples = null;
                }
            }
        }

        if (!hadAudio)
        {
            Array.Clear(destination, 0, BufferSamples);
            return false;
        }

        for (int i = 0; i < BufferSamples; i++)
            destination[i] = (short)Math.Clamp(mixScratch[i] / Quieter, short.MinValue, short.MaxValue);
        return true;
    }

    // Prepare a whole batch before the first write. The submission order must
    // match the mixing order, even when several headers finish together.
    internal int FillFreeBuffers(short[][] buffers, bool[] inFlight, int[] ready)
    {
        int count = 0;
        for (int i = 0; i < BufferCount; i++)
        {
            if (inFlight[i]) continue;
            if (!MixBlock(buffers[i])) break;
            ready[count++] = i;
        }
        return count;
    }

    private bool HasActiveVoices()
    {
        lock (gate)
        {
            for (int i = 0; i < voices.Length; i++)
            {
                if (voices[i].Samples is not null)
                    return true;
            }
            return false;
        }
    }

    private void ClearVoices()
    {
        lock (gate)
        {
            Array.Clear(voices, 0, voices.Length);
        }
    }

    private static WaveFormatEx Format() => new()
    {
        FormatTag = 1, // WAVE_FORMAT_PCM
        Channels = OutputChannels,
        SamplesPerSec = SampleRate,
        BitsPerSample = 16,
        BlockAlign = OutputChannels * 2,
        AvgBytesPerSec = SampleRate * OutputChannels * 2,
        Size = 0,
    };

    private void MixerLoop()
    {
        var buffers = new short[BufferCount][];
        var bufferPins = new GCHandle[BufferCount];
        var headers = new WaveHdr[BufferCount];
        var inFlight = new bool[BufferCount];
        var prepared = new bool[BufferCount];
        var ready = new int[BufferCount];
        GCHandle headersPin = default;
        IntPtr waveOut = IntPtr.Zero;
        uint hdrSize = (uint)Marshal.SizeOf<WaveHdr>();
        var waitHandles = new WaitHandle[] { wake, waveEvent };
        var silence = new short[BufferSamples * 10];
        var quietHeader = new WaveHdr[1];
        GCHandle silencePin = default, quietPin = default;
        IntPtr quiet = IntPtr.Zero;
        bool held = false; // Windows kept a stream, so its memory must stay where it is.

        void StopSilence()
        {
            if (quiet == IntPtr.Zero) return;
            _ = waveOutReset(quiet);
            _ = waveOutUnprepareHeader(quiet, quietPin.AddrOfPinnedObject(), hdrSize);
            held |= waveOutClose(quiet) != 0;
            quiet = IntPtr.Zero;
        }

        void PlaySilence()
        {
            if (quiet != IntPtr.Zero || held) return;
            var format = Format();
            if (waveOutOpen(out quiet, WaveMapper, ref format, IntPtr.Zero, IntPtr.Zero, 0) != 0)
            {
                quiet = IntPtr.Zero;
                return;
            }
            quietHeader[0] = new WaveHdr
            {
                Data = silencePin.AddrOfPinnedObject(),
                BufferLength = (uint)(silence.Length * sizeof(short)),
                Loops = uint.MaxValue,
            };
            IntPtr header = quietPin.AddrOfPinnedObject();
            bool ready = waveOutPrepareHeader(quiet, header, hdrSize) == 0;
            quietHeader[0].Flags |= WhdrLoop;
            if (!ready || waveOutWrite(quiet, header, hdrSize) != 0) StopSilence();
        }

        void CloseDevice()
        {
            if (waveOut == IntPtr.Zero) return;
            try
            {
                _ = waveOutReset(waveOut);
                IntPtr headersAddr = headersPin.AddrOfPinnedObject();
                for (int i = 0; i < BufferCount; i++)
                {
                    if (prepared[i])
                    {
                        IntPtr hdrPtr = IntPtr.Add(headersAddr, i * (int)hdrSize);
                        _ = waveOutUnprepareHeader(waveOut, hdrPtr, hdrSize);
                        prepared[i] = false;
                    }
                    inFlight[i] = false;
                }
                held |= waveOutClose(waveOut) != 0;
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }
            finally
            {
                waveOut = IntPtr.Zero;
            }
        }

        bool OpenDevice()
        {
            var format = Format();
            waveEvent.Reset();
            uint res = waveOutOpen(
                out waveOut,
                WaveMapper,
                ref format,
                waveEvent.SafeWaitHandle.DangerousGetHandle(),
                IntPtr.Zero,
                CallbackEvent);
            if (res != 0 || waveOut == IntPtr.Zero)
            {
                waveOut = IntPtr.Zero;
                return false;
            }

            IntPtr headersAddr = headersPin.AddrOfPinnedObject();
            for (int i = 0; i < BufferCount; i++)
            {
                headers[i] = new WaveHdr
                {
                    Data = bufferPins[i].AddrOfPinnedObject(),
                    BufferLength = (uint)(BufferSamples * sizeof(short)),
                };
                IntPtr hdrPtr = IntPtr.Add(headersAddr, i * (int)hdrSize);
                if (waveOutPrepareHeader(waveOut, hdrPtr, hdrSize) != 0)
                {
                    CloseDevice();
                    return false;
                }
                prepared[i] = true;
                inFlight[i] = false;
            }
            return true;
        }

        try
        {
            for (int i = 0; i < BufferCount; i++)
            {
                buffers[i] = new short[BufferSamples];
                bufferPins[i] = GCHandle.Alloc(buffers[i], GCHandleType.Pinned);
            }
            headersPin = GCHandle.Alloc(headers, GCHandleType.Pinned);
            silencePin = GCHandle.Alloc(silence, GCHandleType.Pinned);
            quietPin = GCHandle.Alloc(quietHeader, GCHandleType.Pinned);
            IntPtr headersAddr = headersPin.AddrOfPinnedObject();

            while (!Volatile.Read(ref disposed))
            {
                if (!HasActiveVoices())
                {
                    if (ReadyFor(Environment.TickCount64) is > 0 and var left)
                    {
                        // The cues come first in case the driver only takes one stream.
                        if (waveOut != IntPtr.Zero || !held && OpenDevice()) PlaySilence();
                        wake.WaitOne(left);
                        continue;
                    }
                    StopSilence();
                    if (waveOut != IntPtr.Zero)
                    {
                        // Keep the device warm briefly for rapid UI navigation, then release it.
                        bool signaled = wake.WaitOne(IdleCloseMs);
                        if (Volatile.Read(ref disposed)) break;
                        if (!signaled && !HasActiveVoices())
                        {
                            CloseDevice();
                            continue;
                        }
                        if (!HasActiveVoices()) continue;
                    }
                    else
                    {
                        wake.WaitOne();
                        continue;
                    }
                }

                if (waveOut == IntPtr.Zero && (held || !OpenDevice()))
                {
                    ClearVoices();
                    continue;
                }

                bool deviceError = false;
                long lastProgress = Environment.TickCount64;
                while (!Volatile.Read(ref disposed))
                {
                    int activeBuffers = 0;
                    for (int i = 0; i < BufferCount; i++)
                    {
                        if (inFlight[i] && (headers[i].Flags & WhdrDone) != 0)
                        {
                            inFlight[i] = false;
                            lastProgress = Environment.TickCount64;
                        }
                        if (inFlight[i])
                            activeBuffers++;
                    }

                    // A disconnected endpoint can stop returning buffers entirely.
                    // Drop the stale cue so the next input can reopen the default device.
                    if (activeBuffers > 0 && Environment.TickCount64 - lastProgress >= StalledDeviceMs)
                        deviceError = true;
                    int count = deviceError ? 0 : FillFreeBuffers(buffers, inFlight, ready);
                    for (int n = 0; n < count; n++)
                    {
                        int i = ready[n];
                        headers[i].Flags &= ~WhdrDone;
                        IntPtr hdrPtr = IntPtr.Add(headersAddr, i * (int)hdrSize);
                        if (waveOutWrite(waveOut, hdrPtr, hdrSize) != 0)
                        {
                            deviceError = true;
                            break;
                        }
                        inFlight[i] = true;
                        activeBuffers++;
                    }

                    if (deviceError)
                    {
                        CloseDevice();
                        StopSilence(); // It was on the same device. The next pass starts it again.
                        ClearVoices();
                        break;
                    }

                    if (activeBuffers == 0)
                        break;

                    // Wait for a buffer completion (or disposal/new trigger wakeup).
                    WaitHandle.WaitAny(waitHandles, 50);
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
        finally
        {
            CloseDevice();
            StopSilence();
            if (!held && headersPin.IsAllocated) headersPin.Free();
            if (!held && silencePin.IsAllocated) silencePin.Free();
            if (!held && quietPin.IsAllocated) quietPin.Free();
            for (int i = 0; i < BufferCount; i++)
            {
                if (!held && bufferPins[i].IsAllocated) bufferPins[i].Free();
            }
        }
    }

    internal static short[]? LoadWave(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var info = new FileInfo(path);
            if (info.Length <= 44 || info.Length > MaxClipBytes) return null;

            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length < 44) return null;
            if (bytes[0] != 'R' || bytes[1] != 'I' || bytes[2] != 'F' || bytes[3] != 'F') return null;
            if (bytes[8] != 'W' || bytes[9] != 'A' || bytes[10] != 'V' || bytes[11] != 'E') return null;

            ushort formatTag = 0;
            ushort channels = 0;
            uint sampleRate = 0;
            ushort bitsPerSample = 0;
            bool hasFmt = false;
            int dataOffset = -1;
            int dataSize = 0;

            int pos = 12;
            while (pos + 8 <= bytes.Length)
            {
                uint chunkId = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(pos, 4));
                uint chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(pos + 4, 4));
                pos += 8;
                if (chunkSize > (uint)(bytes.Length - pos)) return null;

                if (chunkId == 0x20746D66u) // "fmt "
                {
                    if (chunkSize < 16) return null;
                    formatTag = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(pos, 2));
                    channels = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(pos + 2, 2));
                    sampleRate = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(pos + 4, 4));
                    bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(pos + 14, 2));
                    hasFmt = true;
                }
                else if (chunkId == 0x61746164u) // "data"
                {
                    dataOffset = pos;
                    dataSize = (int)chunkSize;
                }

                pos += (int)chunkSize + ((chunkSize & 1u) != 0 ? 1 : 0);
            }

            if (!hasFmt || dataOffset < 0 || dataSize <= 0) return null;
            if (formatTag != 1 || bitsPerSample != 16 || sampleRate != SampleRate) return null;
            if (channels is not (1 or 2)) return null;

            int frameBytes = channels * 2;
            int frameCount = dataSize / frameBytes;
            if (frameCount <= 0) return null;

            var stereo = new short[frameCount * OutputChannels];
            var span = bytes.AsSpan(dataOffset, frameCount * frameBytes);
            if (channels == 1)
            {
                for (int i = 0; i < frameCount; i++)
                {
                    short s = BinaryPrimitives.ReadInt16LittleEndian(span.Slice(i * 2, 2));
                    stereo[i * 2] = s;
                    stereo[i * 2 + 1] = s;
                }
            }
            else
            {
                for (int i = 0; i < frameCount * 2; i++)
                    stereo[i] = BinaryPrimitives.ReadInt16LittleEndian(span.Slice(i * 2, 2));
            }
            return stereo;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Debug.WriteLine(ex);
            return null;
        }
    }

    public void Dispose()
    {
        Thread? thread;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            restAt = 0;
            Array.Clear(voices, 0, voices.Length);
            thread = worker;
        }

        wake.Set();
        waveEvent.Set();

        bool joined = thread is null || thread.Join(1000);
        if (joined)
        {
            wake.Dispose();
            waveEvent.Dispose();
        }
    }
}
