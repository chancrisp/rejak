"""Prepare private Jak 1 UI sound effects from this checkout's extracted COMMON.SBK."""
from array import array
import math
from pathlib import Path
import re
import struct
import sys
import wave

SAMPLE_RATE = 48000
TICK_SAMPLES = SAMPLE_RATE // 240  # 989snd ticks handlers at 240 Hz (200 samples @ 48 kHz)

# Exact tables from game/sound/989snd/util.cpp and game/sound/common/voice.cpp.
NOTE_PITCH_TABLE = (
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
)
ADPCM_COEFS = ((0, 0), (60, 0), (115, -52), (98, -55), (122, -60))

# Menu cues mapped to their actual Jak 1 GOAL usage in goal_src/jak1/engine/ui/progress/progress.gc:
#   cursor-up-down (ID  99) -> up/down menu cursor movement (lines 848, 867, 1104, 1110)
#   start-options  (ID 100) -> confirm / save / start option (lines 727, 734, 1080, 1130)
#   cursor-options (ID 101) -> back / cancel / no / dismiss  (lines 730, 755, 1015, 1025, 1047)
#   cursor-l-r     (ID  98) -> left/right option adjustment  (lines 913, 968, 1138, 1142)
# Targets keep UI playback quiet, balanced, and non-fatiguing without changing Windows volume.
MENU_CUES = (
    ("move", "cursor-up-down", -28.0, -14.0),
    ("confirm", "start-options", -26.0, -13.0),
    ("back", "cursor-options", -27.0, -14.0),
    ("adjust", "cursor-l-r", -28.0, -14.0),
)


def _c_div(a: int, b: int) -> int:
    return int(a / b)


def ps1_note2pitch(center_note: int, center_fine: int, note: int = 60, fine: int = 0) -> int:
    """Replicate snd::PS1Note2Pitch / sceSdNote2Pitch from game/sound/989snd/util.cpp."""
    ps1_note = center_note >= 0
    cn = center_note if ps1_note else -center_note
    cf = center_fine & 0xFF
    _fine = fine + cf
    _fine2 = _c_div(_fine + 127 if _fine < 0 else _fine, 128)
    _note = note + _fine2 - cn
    val3 = _c_div(_note, 6) - (1 if _note < 0 else 0)
    offset2 = _fine - _fine2 * 128
    val2 = -1 if _note < 0 else 0
    if val3 < 0:
        val3 -= 1
    val2 = _c_div(val3, 2) - val2
    val = val2 - 2
    offset1 = _note - (val2 * 12)
    if offset1 < 0 or (offset1 == 0 and offset2 < 0):
        offset1 += 12
        val = val2 - 3
    if offset2 < 0:
        offset1 = (offset1 - 1) + _fine2
        offset2 += (_fine2 + 1) * 128
    ret = (NOTE_PITCH_TABLE[offset1] * NOTE_PITCH_TABLE[offset2 + 12]) // 0x10000
    if val < 0:
        ret = (ret + (1 << (-val - 1))) >> -val
    if ps1_note:
        ret = (44100 * (ret & 0xFFFF)) // 48000
    return ret & 0xFFFF


def load_spu_interp_table(root: Path) -> list[tuple[int, int, int, int]]:
    """Load the exact 256x4 SPU2 Gaussian interpolation table from game/sound/common/interp_table.inc."""
    path = root / "game/sound/common/interp_table.inc"
    if path.is_file():
        text = path.read_text(encoding="ascii")
        rows = [
            tuple(int(v, 0) for v in m.split(","))
            for m in re.findall(
                r"\{\s*(-?0x[0-9A-Fa-f]+,\s*-?0x[0-9A-Fa-f]+,\s*-?0x[0-9A-Fa-f]+,\s*-?0x[0-9A-Fa-f]+)\s*\}",
                text,
            )
        ]
        if len(rows) == 256:
            return rows
    # Clean Catmull-Rom fallback if run outside a full checkout.
    table = []
    for i in range(256):
        t = i / 256.0
        w0 = -0.5 * t * (1 - t) * (1 - t)
        w1 = 1.0 - 2.5 * t * t + 1.5 * t * t * t
        w2 = 0.5 * t * (1 + 4 * t - 3 * t * t)
        w3 = -0.5 * t * t * (1 - t)
        table.append(tuple(round(w * 32768) for w in (w0, w1, w2, w3)))
    return table


def parse_common_sbk(sbk_path: Path):
    """Parse Overlord SoundBank header and 989snd SBlk chunk from Jak 1 COMMON.SBK."""
    data = sbk_path.read_bytes()
    if len(data) < 24:
        raise ValueError(f"SBK file too small: {sbk_path}")
    bank_name = data[:16].split(b"\0", 1)[0].decode("ascii", "replace")
    if bank_name not in ("common", "commonj"):
        raise ValueError(f"Expected Jak 1 common bank, found {bank_name!r} in {sbk_path}")
    _, sound_count = struct.unpack_from("<II", data, 16)
    name_to_id: dict[str, int] = {}
    for idx in range(sound_count):
        off = 24 + idx * 20
        name = data[off : off + 16].split(b"\0", 1)[0].decode("ascii", "replace")
        if name and name not in name_to_id:
            name_to_id[name] = idx

    base = (1 if sound_count == 101 else 10) * 2048
    fa_type, num_chunks = struct.unpack_from("<II", data, base)
    if fa_type not in (1, 3) or num_chunks < 2:
        raise ValueError(f"Unexpected FileAttributes ({fa_type}, {num_chunks}) in {sbk_path}")
    chunks = [struct.unpack_from("<II", data, base + 8 + c * 8) for c in range(num_chunks)]
    bank = data[base + chunks[0][0] : base + chunks[0][0] + chunks[0][1]]
    samples = data[base + chunks[1][0] : base + chunks[1][0] + chunks[1][1]]

    if bank[:4] != b"SBlk":
        raise ValueError(f"Expected SBlk SFX block, found {bank[:4]!r} in {sbk_path}")
    version = struct.unpack_from("<I", bank, 4)[0]
    num_sounds = struct.unpack_from("<h", bank, 22)[0]
    first_sound, first_grain = struct.unpack_from("<II", bank, 28)
    grain_data_off = struct.unpack_from("<I", bank, 52)[0] if version >= 2 else 0
    if num_sounds != sound_count:
        raise ValueError(f"Sound count mismatch: Overlord={sound_count}, SBlk={num_sounds}")

    return name_to_id, bank, samples, version, first_sound, first_grain, grain_data_off


def decode_adpcm(samples: bytes, offset: int) -> tuple[list[int], int]:
    """Decode non-looping PS2 SPU2 ADPCM blocks starting at byte offset."""
    decoded: list[int] = []
    hist1 = 0
    hist2 = 0
    pos = offset
    blocks = 0
    while pos + 16 <= len(samples):
        b0 = samples[pos]
        b1 = samples[pos + 1]
        shift = b0 & 0x0F
        filt = (b0 >> 4) & 0x07
        c0, c1 = ADPCM_COEFS[filt] if filt < len(ADPCM_COEFS) else (0, 0)
        for byte in samples[pos + 2 : pos + 16]:
            for nib in (byte & 0x0F, (byte >> 4) & 0x0F):
                s = nib << 12
                if s >= 0x8000:
                    s -= 0x10000
                s >>= shift
                s += (c0 * hist1) >> 6
                s += (c1 * hist2) >> 6
                if s > 32767:
                    s = 32767
                elif s < -32768:
                    s = -32768
                hist2 = hist1
                hist1 = s
                decoded.append(s)
        pos += 16
        blocks += 1
        if b1 & 0x01:  # LoopEnd
            break
    return decoded, blocks


def resample_spu2(raw: list[int], pitch: int, interp: list[tuple[int, int, int, int]]) -> list[float]:
    """Resample decoded ADPCM samples at SPU2 pitch using 4-tap Gaussian interpolation."""
    if not raw or pitch <= 0:
        return []
    step = min(pitch, 0x3FFF)
    # Pad 2 leading zeros and 4 trailing zeros matching SPU2 voice startup/drain.
    padded = [0, 0, *raw, 0, 0, 0, 0]
    limit = len(raw) + 2
    out: list[float] = []
    pos = 0
    counter = 0
    while pos < limit:
        w0, w1, w2, w3 = interp[(counter & 0x0FF0) >> 4]
        s = (
            ((padded[pos] * w0) >> 15)
            + ((padded[pos + 1] * w1) >> 15)
            + ((padded[pos + 2] * w2) >> 15)
            + ((padded[pos + 3] * w3) >> 15)
        )
        out.append(float(s))
        counter += step
        pos += counter >> 12
        counter &= 0xFFF
    return out


def render_sfx(
    bank: bytes,
    samples: bytes,
    version: int,
    first_sound: int,
    first_grain: int,
    grain_data_off: int,
    sound_id: int,
    interp: list[tuple[int, int, int, int]],
):
    """Render all tone grains of an SBlk sound entry into float samples at 48 kHz."""
    soff = first_sound + sound_id * 12
    sfx_vol, _vol_grp, _pan, ngrains, _inst, _sflags, first_sfx_grain = struct.unpack_from("<bbhbbHI", bank, soff)
    gpos = first_grain + first_sfx_grain
    mix: list[float] = []
    meta = []
    for _ in range(ngrains):
        if version < 2:
            gtype, gdelay = struct.unpack_from("<Ii", bank, gpos)
            tbuf = bank[gpos + 8 : gpos + 32]
            gpos += 0x28
        else:
            op, gdelay = struct.unpack_from("<Ii", bank, gpos)
            gtype = (op >> 24) & 0xFF
            val = op & 0xFFFFFF
            gpos += 8
            tbuf = bank[grain_data_off + val : grain_data_off + val + 24]
        if gtype not in (1, 9):  # TONE / TONE2
            continue
        (
            _prio, tvol, cnote, cfine, _tpan, _mlo, _mhi, _pblo, _pbhi,
            _adsr1, _adsr2, tflags, samp_off, _res1,
        ) = struct.unpack("<bbbbhbbbbHHHII", tbuf)
        if tflags & 0x08:  # SPU noise voice unsupported
            continue
        pitch = ps1_note2pitch(cnote, cfine, 60, 0)
        raw, blocks = decode_adpcm(samples, samp_off)
        voice = resample_spu2(raw, pitch, interp)
        gain = ((max(sfx_vol, 0) / 127.0) * (max(tvol, 0) / 127.0)) ** 2
        delay_samps = max(gdelay, 0) * TICK_SAMPLES
        need = delay_samps + len(voice)
        if len(mix) < need:
            mix.extend([0.0] * (need - len(mix)))
        for i, sample in enumerate(voice):
            mix[delay_samps + i] += sample * gain
        meta.append((samp_off, blocks, cnote, cfine, pitch))
    return mix, meta


def level_and_polish(signal: list[float], target_rms_db: float, max_peak_db: float) -> tuple[array, dict]:
    """Remove DC, apply tiny click-free fades, and level to quiet balanced UI loudness."""
    if not signal:
        raise ValueError("Rendered sound is empty")
    n = len(signal)
    dc = sum(signal) / n
    centered = [x - dc for x in signal]

    # Smooth cosine fade-in (1.5 ms) and fade-out (8 ms) to guarantee zero clicks.
    fade_in = min(int(SAMPLE_RATE * 0.0015), n // 8)
    fade_out = min(int(SAMPLE_RATE * 0.008), n // 4)
    for i in range(fade_in):
        centered[i] *= 0.5 * (1.0 - math.cos(math.pi * i / fade_in))
    for i in range(fade_out):
        centered[n - 1 - i] *= 0.5 * (1.0 - math.cos(math.pi * i / fade_out))

    peak = max(abs(x) for x in centered)
    if peak <= 0.0:
        raise ValueError("Rendered sound is silent")

    # Measure RMS over active region (> -40 dB relative to peak) so tails don't skew loudness.
    thresh = peak * 0.01
    active = [x for x in centered if abs(x) >= thresh]
    active_rms = math.sqrt(sum(x * x for x in active) / len(active))

    target_rms = 32768.0 * (10.0 ** (target_rms_db / 20.0))
    max_peak = 32768.0 * (10.0 ** (max_peak_db / 20.0))
    scale = min(target_rms / active_rms, max_peak / peak)

    pcm = array("h")
    for x in centered:
        v = round(x * scale)
        pcm.append(32767 if v > 32767 else (-32768 if v < -32768 else v))

    out_peak = max(abs(v) for v in pcm)
    out_active = [v for v in pcm if abs(v) >= out_peak * 0.01]
    out_rms = math.sqrt(sum(v * v for v in out_active) / len(out_active))
    stats = {
        "samples": len(pcm),
        "duration_ms": len(pcm) * 1000.0 / SAMPLE_RATE,
        "peak": out_peak,
        "peak_dbfs": 20.0 * math.log10(max(out_peak, 1e-9) / 32768.0),
        "active_rms_dbfs": 20.0 * math.log10(max(out_rms, 1e-9) / 32768.0),
        "dc": sum(pcm) / len(pcm),
    }
    return pcm, stats


def write_wav(path: Path, pcm: array) -> None:
    if sys.byteorder != "little":
        pcm = array("h", pcm)
        pcm.byteswap()
    with wave.open(str(path), "wb") as wf:
        wf.setnchannels(1)
        wf.setsampwidth(2)
        wf.setframerate(SAMPLE_RATE)
        wf.writeframes(pcm.tobytes())


def find_common_sbk(root: Path, explicit: str | None) -> Path:
    if explicit:
        path = Path(explicit)
        if not path.is_file():
            raise SystemExit(f"COMMON.SBK not found: {path}")
        return path
    for rel in ("iso_data/jak1/SBK/COMMON.SBK", "out/jak1/iso/COMMON.SBK"):
        candidate = root / rel
        if candidate.is_file():
            return candidate
    raise SystemExit(
        "Jak 1 COMMON.SBK not found (checked iso_data/jak1/SBK/COMMON.SBK and out/jak1/iso/COMMON.SBK)."
    )


def main() -> None:
    if len(sys.argv) > 2:
        raise SystemExit("Usage: python launcher/prepare_sounds.py [path/to/COMMON.SBK]")
    root = Path(__file__).resolve().parents[1]
    sbk_path = find_common_sbk(root, sys.argv[1] if len(sys.argv) == 2 else None)
    out_dir = root / "out/launcher/sounds"
    out_dir.mkdir(parents=True, exist_ok=True)

    interp = load_spu_interp_table(root)
    name_to_id, bank, samples, version, first_sound, first_grain, grain_data_off = parse_common_sbk(sbk_path)

    print(f"Source: {sbk_path}")
    print(f"Output: {out_dir}")
    for out_name, sfx_name, target_rms_db, max_peak_db in MENU_CUES:
        if sfx_name not in name_to_id:
            raise SystemExit(f"Sound {sfx_name!r} missing from {sbk_path}")
        sound_id = name_to_id[sfx_name]
        signal, meta = render_sfx(
            bank, samples, version, first_sound, first_grain, grain_data_off, sound_id, interp
        )
        pcm, stats = level_and_polish(signal, target_rms_db, max_peak_db)
        out_path = out_dir / f"{out_name}.wav"
        write_wav(out_path, pcm)
        samp_off, blocks, cnote, cfine, pitch = meta[0]
        eff_hz = SAMPLE_RATE * pitch / 4096.0
        print(
            f"  {out_path.name:<12} <- ID {sound_id:3d} ({sfx_name:<14}) "
            f"vag=0x{samp_off:05x} ({blocks:3d} blks) note={cnote:+d}/{cfine} pitch=0x{pitch:04x} ({eff_hz:5.0f} Hz) "
            f"dur={stats['duration_ms']:5.1f} ms rms={stats['active_rms_dbfs']:5.1f} dBFS "
            f"peak={stats['peak_dbfs']:5.1f} dBFS ({stats['peak']:4d}) dc={stats['dc']:+.2f}"
        )


if __name__ == "__main__":
    main()
