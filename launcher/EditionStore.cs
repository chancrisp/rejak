using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace ReJak.Launcher;

public enum Edition { Faithful, Reimagined }

public sealed record EditionSettings(
    int Fps, int Msaa, float Deadzone, bool Subtitles, bool InvertCameraX, bool VSync,
    bool SmoothMovement = false, int CameraDistance = 0);

/// <summary>
/// Reads and edits the per-edition game profiles and prepares the game process.
/// Expected failures are IOException, InvalidDataException or ArgumentException, with messages meant for the player.
/// Only <see cref="Save"/> and <see cref="Prepare"/> write anything.
/// </summary>
public sealed class EditionStore(string root)
{
    // High half of PC_KERNEL_VERSION (1.10) in goal_src/jak1/pc/pckernel-impl.gc. The game discards
    // a settings file whose major or minor version differs.
    private const ulong SettingsVersion = 0x1000A;

    // The game's direct DLL imports, plus the data needed to start. A * in a file name matches any
    // version, because FFmpeg puts its major version in the name.
    private static readonly string[] RequiredFiles =
    [
        "out/build/Release/bin/ReJak.exe",
        "out/build/Release/bin/SDL3.dll",
        "out/build/Release/bin/avcodec-*.dll",
        "out/build/Release/bin/avformat-*.dll",
        "out/build/Release/bin/avutil-*.dll",
        "out/build/Release/bin/common.dll",
        "out/build/Release/bin/discord-rpc.dll",
        "out/build/Release/bin/fmt.dll",
        "out/build/Release/bin/imgui.dll",
        "out/build/Release/bin/libcurl.dll",
        "out/build/Release/bin/libtinyfiledialogs.dll",
        "out/build/Release/bin/lzokay.dll",
        "out/build/Release/bin/mman.dll",
        "out/build/Release/bin/replxx.dll",
        "out/build/Release/bin/sqlite3.dll",
        "out/build/Release/bin/stb_image.dll",
        "out/build/Release/bin/tree-sitter.dll",
        "out/jak1/iso/KERNEL.CGO",
        "out/jak1/iso/GAME.CGO",
        "out/jak1/iso/TIT.DGO",
        "out/jak1/iso/INT.DGO",
        "out/jak1/iso/VI1.DGO",
        "out/jak1/iso/MIS.DGO",
        "out/jak1/iso/TRA.DGO",
        "out/jak1/iso/TRA.VIS",
        "out/jak1/iso/VAGDIR.AYB",
        "out/jak1/iso/VAGWAD.ENG",
        "out/jak1/fr3/GAME.fr3",
        "out/jak1/fr3/title.fr3",
        "out/jak1/fr3/intro.fr3",
        "out/jak1/fr3/village1.fr3",
        "out/jak1/fr3/misty.fr3",
        "out/jak1/fr3/training.fr3",
        "game/graphics/opengl_renderer/shaders/collision.frag",
    ];

    private readonly string _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

    public string ProfilePath(Edition edition) => Path.Combine(_root, edition switch
    {
        Edition.Faithful => ".rejak-player",
        Edition.Reimagined => ".rejak-reimagined",
        _ => throw new ArgumentException("Unknown edition."),
    });

    public EditionSettings Read(Edition edition) => Guard(() =>
    {
        CheckProfile(edition);
        var path = SettingsFile(edition, "pc-settings.gc");
        var defaults = Defaults(edition);
        if (Exists(path)) return Document.Parse(path, File.ReadAllBytes(path)).Read(defaults);
        // Only seed the high-rate preset for a new profile. Missing keys in
        // existing Faithful files must keep their engine defaults.
        return edition == Edition.Faithful ? defaults with { Fps = 120, VSync = false, InvertCameraX = false } : defaults;
    });

    public void Save(Edition edition, EditionSettings settings) => Guard(() =>
    {
        Validate(settings);
        CheckProfile(edition);
        var path = SettingsFile(edition, "pc-settings.gc");
        if (!Exists(path))
        {
            WriteFile(path, NewSettingsFile(settings), null);
            return true;
        }
        var original = File.ReadAllBytes(path);
        var document = Document.Parse(path, original);
        document.Read(Defaults(edition)); // Refuse to edit a file we cannot fully interpret.
        var updated = document.Update(settings);
        if (!updated.AsSpan().SequenceEqual(original))
            WriteFile(path, updated, original);
        return true;
    });

    public ProcessStartInfo Prepare(Edition edition) => Guard(() =>
    {
        // Every check runs before the first write.
        var missing = RequiredFiles.Where(file => !HasContent(FromRoot(file))).ToArray();
        if (missing.Length > 0)
        {
            var more = missing.Length > 3 ? $"\nand {missing.Length - 3} more" : "";
            throw new FileNotFoundException(
                $"Missing or empty game files:\n{string.Join('\n', missing.Take(3))}{more}\n" +
                "Build the Release game and extract the Jak 1 data, then try again.");
        }

        var settings = Read(edition);
        var input = SettingsFile(edition, "input-settings.json");
        CheckJson(input);
        CheckJson(SettingsFile(edition, "display-settings.json"));

        // An existing Faithful file is left as it is: its missing keys already mean the engine
        // defaults. The preview's defaults differ, so they have to be written out.
        if (edition != Edition.Faithful || !Exists(SettingsFile(edition, "pc-settings.gc")))
            Save(edition, settings);
        if (!Exists(input))
            WriteFile(input, "{\n  \"keyboard_enabled\": true\n}\n"u8.ToArray(), null);

        var start = new ProcessStartInfo(FromRoot(RequiredFiles[0]))
        {
            WorkingDirectory = _root,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        // Opt in per launch. No system-wide or persistent game settings change.
        if (edition == Edition.Reimagined)
            start.ArgumentList.Add("--reimagined-terrain");
        foreach (var argument in new[]
                 {
                     "--game", "jak1", "--proj-path", _root, "--config-path", ProfilePath(edition),
                     "--", "-boot", "-fakeiso",
                 })
            start.ArgumentList.Add(argument);
        return start;
    });

    // Faithful matches the engine's own defaults (reset-* in pckernel-h.gc and pckernel-impl.gc).
    private static EditionSettings Defaults(Edition edition) => edition == Edition.Faithful
        ? new(60, 1, 0.3f, false, true, true)
        : new(150, 4, 0.18f, false, false, false);

    private static void Validate(EditionSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (Problem(settings) is { } problem)
            throw new ArgumentException(problem);
    }

    private static string? Problem(EditionSettings settings) =>
        settings.Fps is < 50 or > 300 ? "Frame rate must be from 50 to 300."
        : settings.Msaa is not (1 or 2 or 4 or 8 or 16) ? "MSAA must be 1, 2, 4, 8 or 16."
        : settings.CameraDistance is < 0 or > 2 ? "Select Original, Far or Farther for camera distance."
        : !(settings.Deadzone >= 0 && settings.Deadzone <= 1) ? "Stick deadzone must be from 0 to 1."
        : null;

    private static (string Key, string Value)[] Entries(EditionSettings settings) =>
    [
        ("fps", settings.Fps.ToString(CultureInfo.InvariantCulture)),
        ("msaa", settings.Msaa.ToString(CultureInfo.InvariantCulture)),
        ("vsync", Symbol(settings.VSync)),
        ("stick-deadzone", settings.Deadzone.ToString("F4", CultureInfo.InvariantCulture)),
        ("third-camera-h-inverted?", Symbol(settings.InvertCameraX)),
        ("subtitles?", Symbol(settings.Subtitles)),
        ("camera-distance", settings.CameraDistance.ToString(CultureInfo.InvariantCulture)),
        ("smooth-movement?", Symbol(settings.SmoothMovement)),
    ];

    private static string Symbol(bool value) => value ? "#t" : "#f";

    // Older game builds reject unknown keys. Only write extensions when opted in.
    private static bool Omit(string key, EditionSettings settings) => key switch
    {
        "smooth-movement?" => !settings.SmoothMovement,
        "camera-distance" => settings.CameraDistance == 0,
        _ => false
    };

    // fps comes first because loading it can turn vsync off. Resolution is left for the game to pick.
    private static byte[] NewSettingsFile(EditionSettings settings) => Encoding.Latin1.GetBytes(
        "(settings #x1000A00040000\n" +
        string.Concat(Entries(settings).Where(entry => !Omit(entry.Key, settings))
            .Select(entry => $"  ({entry.Key} {entry.Value})\n")) +
        "  (discord-rpc? #f)\n  )\n");

    private string FromRoot(string relative) => Path.GetFullPath(relative, _root);

    private static bool HasContent(string path)
    {
        var folder = new DirectoryInfo(Path.GetDirectoryName(path)!);
        return folder.Exists && folder.EnumerateFiles(Path.GetFileName(path)).Any(file => file.Length > 0);
    }

    private string SettingsFile(Edition edition, string name) =>
        Path.Combine(ProfilePath(edition), "OpenGOAL", "jak1", "settings", name);

    private void CheckProfile(Edition edition)
    {
        if (!Directory.Exists(_root))
            throw new DirectoryNotFoundException($"The ReJak folder was not found: {_root}");
        var profile = ProfilePath(edition);
        var game = Path.Combine(profile, "OpenGOAL", "jak1");
        foreach (var folder in new[]
                 {
                     profile, Path.Combine(profile, "OpenGOAL"), game, Path.Combine(game, "settings"),
                     Path.Combine(game, "saves"),
                 })
        {
            if (File.Exists(folder))
                throw new IOException($"A file is blocking a player folder. Move or rename it: {folder}");
            // A link in either direction could merge the two profiles.
            if (new DirectoryInfo(folder).LinkTarget is not null)
                throw new IOException($"The {edition} profile requires its own local folder. Check the link at {folder}");
        }
    }

    private static bool Exists(string path)
    {
        if (Directory.Exists(path))
            throw new IOException($"A folder is blocking a settings file. Move or rename it: {path}");
        var file = new FileInfo(path);
        if (file.LinkTarget is not null)
            throw new IOException($"This settings file is a link. Replace it with a regular file: {path}");
        return file.Exists;
    }

    // The game falls back to defaults on bad JSON and later saves over it, so stop first.
    private static void CheckJson(string path)
    {
        if (!Exists(path))
            return;
        ReadOnlyMemory<byte> bytes = File.ReadAllBytes(path);
        if (bytes.Span.StartsWith("\uFEFF"u8))
            bytes = bytes[3..];
        try
        {
            using var json = JsonDocument.Parse(bytes, new() { CommentHandling = JsonCommentHandling.Skip });
            if (json.RootElement.ValueKind == JsonValueKind.Object)
                return;
        }
        catch (JsonException)
        {
        }
        throw new InvalidDataException($"This settings file is damaged. Repair or rename it, then try again: {path}");
    }

    /// <summary>Writes beside the target, then swaps it in, so a failure never leaves a partial file.</summary>
    private static void WriteFile(string path, byte[] content, byte[]? expected)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(content);
                stream.Flush(true);
            }
            if (expected is not null && !File.ReadAllBytes(path).AsSpan().SequenceEqual(expected))
                throw new IOException($"The settings changed while saving. Close the game and try again: {path}");
            // Without overwrite this fails if another process created the file first.
            File.Move(temporary, path, overwrite: expected is not null);
        }
        catch
        {
            try { File.Delete(temporary); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    private static T Guard<T>(Func<T> action)
    {
        try
        {
            return action();
        }
        catch (UnauthorizedAccessException e)
        {
            throw new IOException($"Windows denied access to a ReJak file. Close the game and check that the file is not read-only. {e.Message}", e);
        }
    }

    /// <summary>
    /// Positions inside pc-settings.gc, following the game's reader: whitespace and brackets are the only
    /// delimiters. Latin-1 maps bytes one to one, so everything outside an edited value survives exactly.
    /// </summary>
    private sealed class Document
    {
        private readonly string _path;
        private readonly string _text;
        private readonly List<(string Key, int Open, int Start, int End, int Close, bool Single)> _entries = [];
        private int _position;
        private int _versionEnd;
        private int _lastEntryEnd;

        private Document(string path, byte[] bytes) => (_path, _text) = (path, Encoding.Latin1.GetString(bytes));

        public static Document Parse(string path, byte[] bytes)
        {
            var document = new Document(path, bytes);
            document.Parse();
            return document;
        }

        private void Parse()
        {
            SkipSpace();
            Expect('(');
            if (Word() != "settings")
                throw Damaged();
            SkipSpace();
            var version = Word();
            if (!version.StartsWith("#x", StringComparison.OrdinalIgnoreCase) ||
                !ulong.TryParse(version.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var number))
                throw Damaged();
            if (number >> 32 != SettingsVersion)
                throw new InvalidDataException(
                    $"These settings are from a different game version. Rename the file to start with new settings: {_path}");
            _versionEnd = _lastEntryEnd = _position;

            for (SkipSpace(); Peek() == '('; SkipSpace())
            {
                var open = _position++;
                var key = Word();
                if (key.Length == 0)
                    throw Damaged();
                SkipSpace();
                var start = _position;
                Word();
                var end = _position;
                SkipSpace();
                var single = end > start && Peek() == ')';
                for (var depth = 1; depth > 0; _position++)
                {
                    if (Peek() is not { } c)
                        throw Damaged();
                    depth += c == '(' ? 1 : c == ')' ? -1 : 0;
                }
                _entries.Add((key, open, start, end, _position, single));
                _lastEntryEnd = _position;
            }
            Expect(')');
            SkipSpace();
            if (Peek() is not null)
                throw Damaged();
        }

        public EditionSettings Read(EditionSettings defaults)
        {
            var settings = new EditionSettings(
                Value("fps", defaults.Fps, Integer),
                Value("msaa", defaults.Msaa, Integer),
                Value("stick-deadzone", defaults.Deadzone, Number),
                Value("subtitles?", defaults.Subtitles, Boolean),
                Value("third-camera-h-inverted?", defaults.InvertCameraX, Boolean),
                Value("vsync", defaults.VSync, Boolean),
                Value("smooth-movement?", defaults.SmoothMovement, Boolean),
                Value("camera-distance", defaults.CameraDistance, Integer));
            return Problem(settings) is { } problem
                ? throw new InvalidDataException($"{problem} Correct this file, then try again: {_path}")
                : settings;
        }

        public byte[] Update(EditionSettings settings)
        {
            var current = Read(settings); // Missing keys read as the new value and are added below.
            var values = Entries(settings);
            var old = Entries(current);
            var newline = _text.Contains("\r\n") ? "\r\n" : "\n";
            var edits = new List<(int Start, int End, string Text)>();

            // Loading fps can turn vsync off, so when vsync is on every fps entry has to come first.
            // The two keys trade places and the rest of the file stays put.
            var ordered = _entries.Where(entry => entry.Key is "fps" or "vsync").ToArray();
            var fpsCount = ordered.Count(entry => entry.Key == "fps");
            var reorder = settings.VSync && fpsCount < ordered.Length && ordered[^1].Key == "fps";
            if (reorder)
                edits.AddRange(ordered.Select((entry, i) => (entry.Open, entry.Close,
                    i < fpsCount ? $"(fps {settings.Fps.ToString(CultureInfo.InvariantCulture)})" : "(vsync #t)")));

            for (var i = 0; i < values.Length; i++)
            {
                var (key, value) = values[i];
                if (reorder && (key is "fps" or "vsync"))
                    continue;
                var matches = _entries.Where(entry => entry.Key == key).ToArray();
                if (Omit(key, settings))
                {
                    foreach (var entry in matches)
                    {
                        // Remove our own indentation too, so repeated toggles don't grow the file.
                        var prefix = newline + "  ";
                        var start = _text.AsSpan(entry.Close).StartsWith(newline, StringComparison.Ordinal) &&
                                    _text.AsSpan(0, entry.Open).EndsWith(prefix, StringComparison.Ordinal)
                            ? entry.Open - prefix.Length : entry.Open;
                        edits.Add((start, entry.Close, ""));
                    }
                }
                else if (matches.Length == 0)
                {
                    // A new fps goes first, ahead of any vsync.
                    var at = key == "fps" ? _versionEnd : _lastEntryEnd;
                    edits.Add((at, at, $"{newline}  ({key} {value})"));
                }
                else if (value != old[i].Value)
                {
                    edits.AddRange(matches.Select(entry => (entry.Start, entry.End, value)));
                }
            }

            var result = new StringBuilder();
            var position = 0;
            // Insert missing keys before removing an optional entry at the same offset.
            foreach (var (start, end, text) in edits.OrderBy(edit => edit.Start).ThenBy(edit => edit.End))
            {
                result.Append(_text, position, start - position).Append(text);
                position = end;
            }
            return Encoding.Latin1.GetBytes(result.Append(_text, position, _text.Length - position).ToString());
        }

        // The game applies repeated keys in order, so the last one wins.
        private T Value<T>(string key, T fallback, Func<string, T?> parse) where T : struct
        {
            var value = fallback;
            foreach (var entry in _entries.Where(entry => entry.Key == key))
            {
                value = (entry.Single ? parse(_text[entry.Start..entry.End]) : null)
                    ?? throw new InvalidDataException($"The \"{key}\" setting is damaged. Correct this file, then try again: {_path}");
            }
            return value;
        }

        private static int? Integer(string text) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : null;

        private static float? Number(string text) =>
            float.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value : null;

        private static bool? Boolean(string text) => text switch { "#t" => true, "#f" => false, _ => null };

        private char? Peek() => _position < _text.Length ? _text[_position] : null;

        private void SkipSpace()
        {
            while (Peek() is ' ' or '\t' or '\r' or '\n')
                _position++;
        }

        private string Word()
        {
            var start = _position;
            while (Peek() is not (null or ' ' or '\t' or '\r' or '\n' or '(' or ')'))
                _position++;
            return _text[start.._position];
        }

        private void Expect(char expected)
        {
            if (Peek() != expected)
                throw Damaged();
            _position++;
        }

        private InvalidDataException Damaged() =>
            new($"This settings file is damaged. Repair or rename it, then try again: {_path}");
    }
}
