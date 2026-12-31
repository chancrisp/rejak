using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace ReJak.Launcher;

public enum Edition { Faithful, Reimagined, Jak2, Jak3, Jak2Reimagined }

internal enum SeedChapter { Sandover, SunTree, RainTree, SunChamber, RainChamber }

internal readonly record struct SeedProgress(int Sun, int Rain)
{
    public bool Available(SeedChapter chapter) => chapter switch
    {
        SeedChapter.Sandover => true,
        SeedChapter.SunTree => Sun >= 1,
        SeedChapter.RainTree => Rain >= 1,
        SeedChapter.SunChamber => Sun >= 2,
        SeedChapter.RainChamber => Rain >= 2,
        _ => false
    };

    public bool Finished(SeedChapter chapter) => chapter switch
    {
        SeedChapter.Sandover => Sun > 0 || Rain > 0,
        SeedChapter.SunTree => Sun >= 2,
        SeedChapter.RainTree => Rain >= 2,
        SeedChapter.SunChamber => Sun >= 3,
        SeedChapter.RainChamber => Rain >= 3,
        _ => false
    };

    public SeedChapter Resume => (Sun, Rain) switch
    {
        (2, _) => SeedChapter.SunChamber,
        (_, 2) => SeedChapter.RainChamber,
        (1, _) => SeedChapter.SunTree,
        (_, 1) => SeedChapter.RainTree,
        _ => SeedChapter.Sandover
    };
}

internal static class EditionNames
{
    public static GameTitle Game(this Edition edition) => edition switch
    {
        Edition.Jak2 or Edition.Jak2Reimagined => GameTitle.Jak2,
        Edition.Jak3 => GameTitle.Jak3,
        _ => GameTitle.Jak1,
    };

    public static string Label(this Edition edition) => edition switch
    {
        Edition.Reimagined => "Jak 1 Reimagined",
        Edition.Jak2Reimagined => "Jak II Reimagined",
        _ => edition.Game().Label(),
    };
}

public enum Ps2Look { Off, Ps2, Tv }

public sealed record EditionSettings(
    int Fps, int Msaa, float Deadzone, bool Subtitles, bool InvertCameraX, bool VSync,
    bool SmoothMovement = false, int CameraDistance = 0, int Saturation = 100,
    bool Mouse = true, bool MouseCamera = true, float MouseX = EditionSettings.MouseXSpeed, float MouseY = EditionSettings.MouseYSpeed)
{
    public const int Ps2Saturation = 75;
    public const float MouseXSpeed = 15, MouseYSpeed = 10;
    public bool SwapTriggers { get; init; } // The in-game R1/R2 setting also affects mapped controls.
    public bool ExtraCheckpoints { get; init; }
    public Ps2Look Look { get; init; }
}

/// <summary>
/// Reads and edits the per-edition game profiles and prepares the game process.
/// Debug Mode has its own profile and is deliberately not an <see cref="Edition"/>.
/// Expected failures are IOException, InvalidDataException or ArgumentException, with messages meant for the player.
/// Only <see cref="Save"/>, <see cref="SaveControls"/>, <see cref="Prepare"/> and <see cref="PrepareDebug"/> write anything.
/// </summary>
public sealed class EditionStore(Installation installation)
{
    public EditionStore(string root) : this(Installation.Checkout(root)) { }
    internal const string Jak2ReimaginedFlag = "--jak2-reimagined";

    // High half of PC_KERNEL_VERSION (1.10) in goal_src/jak1/pc/pckernel-impl.gc. The game discards
    // a settings file whose major or minor version differs.
    private static ulong SettingsVersion(GameTitle title) => title switch
    {
        GameTitle.Jak1 => 0x1000A00040000,
        GameTitle.Jak2 => 0x200000000,
        GameTitle.Jak3 => 0x300000000,
        _ => throw new ArgumentOutOfRangeException(nameof(title)),
    };

    // The data needed to start, under the project folder.
    private static readonly string[] GameData =
    [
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

    private static readonly string[] Jak2Data =
    [
        "out/jak2/iso/KERNEL.CGO", "out/jak2/iso/GAME.CGO", "out/jak2/iso/TITLE.DGO",
        "out/jak2/iso/INTROCST.DGO", "out/jak2/iso/PRI.DGO", "out/jak2/iso/CWI.DGO",
        "out/jak2/iso/VAGDIR.AYB", "out/jak2/iso/VAGWAD.ENG",
        "out/jak2/fr3/GAME.fr3", "out/jak2/fr3/title.fr3", "out/jak2/fr3/introcst.fr3",
        "out/jak2/fr3/prison.fr3", "out/jak2/fr3/forexita.fr3", "out/jak2/fr3/ctywide.fr3",
        "game/graphics/opengl_renderer/shaders/collision.frag",
    ];

    private static readonly string[] Jak3Data =
    [
        "out/jak3/iso/KERNEL.CGO", "out/jak3/iso/GAME.CGO", "out/jak3/iso/TITLE.DGO",
        "out/jak3/iso/INTROCST.DGO", "out/jak3/iso/WIN.DGO", "out/jak3/iso/WCA.DGO",
        "out/jak3/iso/VAGDIR.AYB", "out/jak3/iso/VAGWAD.ENG", "out/jak3/iso/VAGWAD.INT", "out/jak3/iso/0COMMON.TXT",
        "out/jak3/fr3/GAME.fr3", "out/jak3/fr3/title.fr3", "out/jak3/fr3/wasintro.fr3",
        "out/jak3/fr3/wascitya.fr3", "game/graphics/opengl_renderer/shaders/collision.frag",
    ];

    private static string[] RequiredFiles(GameTitle title) => title switch
    {
        GameTitle.Jak1 => GameData, GameTitle.Jak2 => Jak2Data, GameTitle.Jak3 => Jak3Data,
        _ => throw new ArgumentOutOfRangeException(nameof(title)),
    };

    private readonly string _root = installation.Project;

    /// <summary>True when a finished import left everything the game needs to start.</summary>
    public static bool HasGameData(string project, GameTitle title = GameTitle.Jak1) =>
        RequiredFiles(title).All(file => HasContent(Path.GetFullPath(file, project)));

    /// <summary>A profile folder, and the values its missing settings keys stand for.</summary>
    private sealed record Profile(string Name, string Folder, EditionSettings Defaults, bool EngineDefaults,
                                  bool Strict = false, GameTitle Game = GameTitle.Jak1, bool Jak2Enhanced = false);

    private Profile ProfileOf(Edition edition) =>
        new(edition.Label(), ProfilePath(edition), Defaults(edition),
            EngineDefaults: edition != Edition.Reimagined, Game: edition.Game(),
            Jak2Enhanced: edition == Edition.Jak2Reimagined);

    public string DebugProfilePath => Path.Combine(_root, ".rejak-debug");
    public string Jak2DebugProfilePath => Path.Combine(_root, ".rejak-jak2-debug");

    public string Jak3DebugProfilePath => Path.Combine(_root, ".rejak-jak3-debug");

    // Strict because this profile must never reach a player's saves, even through a link the player made.
    private Profile DebugProfile =>
        new("Debug Mode", DebugProfilePath, Defaults(Edition.Faithful), EngineDefaults: true, Strict: true);

    public string ProfilePath(Edition edition) => Path.Combine(installation.Profiles, edition switch
    {
        Edition.Faithful => ".rejak-player",
        Edition.Reimagined => ".rejak-reimagined",
        Edition.Jak2 => ".rejak-jak2-player",
        Edition.Jak2Reimagined => ".rejak-jak2-reimagined",
        Edition.Jak3 => ".rejak-jak3-player",
        _ => throw new ArgumentException("Unknown edition."),
    });

    public EditionSettings Read(Edition edition) => Guard(() =>
    {
        var profile = ProfileOf(edition);
        var settings = Read(profile);
        return settings with { ExtraCheckpoints = ExtraRetries(profile, out _), Look = LookOf(profile, out _) };
    });

    // The game rewrites pc-settings.gc on exit. Store the opt-in beside it,
    // so an older runtime cannot silently discard it or modify a save slot.
    private const string RetryFile = "rejak-checkpoints.txt";
    private static bool ExtraRetries(Profile profile, out byte[]? original)
    {
        original = null;
        if (profile.Game != GameTitle.Jak2 || profile.Strict) return false;
        var path = SettingsFile(profile, RetryFile);
        if (!Exists(path)) return false;
        if (new FileInfo(path).Length <= 32)
        {
            original = File.ReadAllBytes(path);
            var value = Encoding.UTF8.GetString(original).Trim();
            if (value is "on" or "off") return value == "on";
        }
        throw new InvalidDataException($"Check {path}. Set the value to on or off.");
    }

    // Kept beside pc-settings.gc for the same reason. Off leaves no file behind for new profiles.
    private const string LookFile = "rejak-ps2-look.txt";
    private static readonly string[] LookNames = ["off", "ps2", "tv"];
    private static Ps2Look LookOf(Profile profile, out byte[]? original)
    {
        original = null;
        var path = SettingsFile(profile, LookFile);
        if (!Exists(path)) return Ps2Look.Off;
        if (new FileInfo(path).Length <= 32)
        {
            original = File.ReadAllBytes(path);
            var index = Array.IndexOf(LookNames, Encoding.UTF8.GetString(original).Trim());
            if (index >= 0) return (Ps2Look)index;
        }
        throw new InvalidDataException($"Check {path}. Set the value to off, ps2 or tv.");
    }

    // Beta 0.2 and earlier started Jak II and Jak 3 with Discord off. Turn it on once per profile.
    // The marker keeps a player's own choice from then on.
    private const string DiscordFile = "rejak-discord.txt";
    private static void ShowOnDiscord(Profile profile)
    {
        var marker = SettingsFile(profile, DiscordFile);
        if (profile.Game == GameTitle.Jak1 || Exists(marker)) return;
        try
        {
            // The marker comes first, so a failure can never undo a player's choice on every launch.
            WriteFile(marker, "on\n"u8.ToArray(), null);
            var path = SettingsFile(profile, "pc-settings.gc");
            var original = File.ReadAllBytes(path);
            var updated = Document.Parse(path, original, profile.Game).Set("discord-rpc?", "#t");
            if (!updated.AsSpan().SequenceEqual(original))
                WriteFile(path, updated, original);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Discord is optional. The game still starts from settings that cannot be changed.
        }
    }

    private EditionSettings Read(Profile profile) => Guard(() =>
    {
        CheckProfile(profile);
        var path = SettingsFile(profile, "pc-settings.gc");
        var defaults = profile.Defaults;
        if (Exists(path)) return Document.Parse(path, File.ReadAllBytes(path), profile.Game).Read(defaults);
        // Only seed the high-rate preset for a new profile. Missing keys in
        // existing Faithful files must keep their engine defaults.
        if (profile.Jak2Enhanced)
            return defaults with { Fps = 120, Msaa = 4, Deadzone = .18f, VSync = false, InvertCameraX = false };
        return profile.EngineDefaults
            ? defaults with { Fps = 120, VSync = false, InvertCameraX = false }
            : defaults;
    });

    public void Save(Edition edition, EditionSettings settings) => Guard(() =>
    {
        var profile = ProfileOf(edition);
        CheckProfile(profile);
        var current = ExtraRetries(profile,out var original);
        var look = LookOf(profile, out var oldLook);
        Save(profile,settings);
        if (profile.Game == GameTitle.Jak2 && current != settings.ExtraCheckpoints)
            WriteFile(SettingsFile(profile, RetryFile), Encoding.UTF8.GetBytes(settings.ExtraCheckpoints ? "on\n" : "off\n"), original);
        if (look != settings.Look)
            WriteFile(SettingsFile(profile, LookFile), Encoding.UTF8.GetBytes(LookNames[(int)settings.Look] + "\n"), oldLook);
        return true;
    });

    private void Save(Profile profile, EditionSettings settings) => Guard(() =>
    {
        Validate(settings);
        CheckProfile(profile);
        var path = SettingsFile(profile, "pc-settings.gc");
        if (!Exists(path))
        {
            WriteFile(path, NewSettingsFile(settings, profile.Game), null);
            return true;
        }
        var original = File.ReadAllBytes(path);
        var document = Document.Parse(path, original, profile.Game);
        document.Read(profile.Defaults); // Refuse to edit a file we cannot fully interpret.
        var updated = document.Update(settings);
        if (!updated.AsSpan().SequenceEqual(original))
            WriteFile(path, updated, original);
        return true;
    });

    /// <summary>The keys and buttons saved for an edition, or the defaults for a new one.</summary>
    public Controls ReadControls(Edition edition) => ReadControls(ProfileOf(edition));
    internal Controls ReadTrialControls() => ReadControls(Jak2DebugProfile(reimagined: true));

    private Controls ReadControls(Profile profile) => Guard(() =>
    {
        var settings = Read(profile);
        var path = SettingsFile(profile, "input-settings.json");
        CheckJson(path);
        try { return new Controls(Exists(path) ? File.ReadAllText(path) : null, modernCamera: !settings.InvertCameraX,
                                  title: profile.Game, swapTriggers: settings.SwapTriggers); }
        catch (FormatException e) { throw new InvalidDataException(DamagedFile + path, e); }
    });

    public void SaveControls(Edition edition, Controls controls) => Guard(() =>
    {
        if (!controls.Changed) return true;
        var profile = ProfileOf(edition);
        CheckProfile(profile);
        var path = SettingsFile(profile, "input-settings.json");
        CheckJson(path);
        WriteFile(path, Encoding.UTF8.GetBytes(controls.ToJson()), Exists(path) ? File.ReadAllBytes(path) : null);
        return true;
    });

    // Opt in per launch. Each runtime consumes its own switches.
    public ProcessStartInfo Prepare(Edition edition) =>
        Prepare(ProfileOf(edition), EditionFlags(edition), [], BootArgs(edition));

    private Profile SeedProfile(Edition edition) =>
        new("The Last Seed", Path.Combine(_root, ".rejak-journey"), Defaults(edition),
            EngineDefaults: false, Strict: true, Game: edition.Game());

    // The native runtime writes one immutable marker per chapter. An orphaned
    // key cannot unlock the chamber if the first chapter is missing.
    internal SeedProgress ReadSeedProgress() => Guard(() =>
    {
        var profile = SeedProfile(Edition.Faithful);
        CheckProfile(profile);
        int Completed(string path, int number)
        {
            for (var i = 1; i <= 3; ++i)
            {
                var file = Path.Combine(profile.Folder, $"{path}-{i}.seed");
                if (!Exists(file)) return i - 1;
                var expected = Encoding.ASCII.GetBytes(FormattableString.Invariant($"rejak-seed 1 {i} {number}\n"));
                if (new FileInfo(file).Length != expected.Length ||
                    !File.ReadAllBytes(file).AsSpan().SequenceEqual(expected))
                    throw new InvalidDataException($"The Last Seed could not read {file}. Restore the original progress file and try again.");
            }
            return 3;
        }

        return new SeedProgress(Completed("sun", 1), Completed("rain", 2));
    });

    internal ProcessStartInfo PrepareSeed(SeedChapter chapter, Edition selected)
    {
        var (edition, id) = chapter switch
        {
            SeedChapter.Sandover => (Edition.Faithful, "sandover"),
            SeedChapter.SunTree => (Edition.Jak2, "dead-town-sun"),
            SeedChapter.RainTree => (Edition.Jak2, "dead-town-rain"),
            SeedChapter.SunChamber => (Edition.Jak3, "temple-sun"),
            SeedChapter.RainChamber => (Edition.Jak3, "temple-rain"),
            _ => throw new ArgumentException("Unknown chapter.")
        };
        if (!ReadSeedProgress().Available(chapter))
            throw new InvalidOperationException("Finish the previous chapter on this path first.");
        var title = edition.Game();
        string[] levelFiles = title switch
        {
            GameTitle.Jak2 => ["iso/RUI.DGO", "iso/SAG.DGO", "fr3/ruins.fr3", "fr3/sagehut.fr3"],
            GameTitle.Jak3 => ["iso/WASALL.DGO", "iso/TEMX.DGO", "iso/TEMA.DGO", "fr3/templex.fr3", "fr3/templea.fr3"],
            _ => ["iso/VI1.DGO", "fr3/village1.fr3"]
        };
        if (levelFiles.Any(file => !HasContent(Path.Combine(_root, "out", title.Id(), file))))
            throw new FileNotFoundException($"Open {title.Label()} and finish disc setup to play this chapter.");
        // The route owns its scenery, while input and display choices follow
        // the matching game. No Reimagined, checkpoint or debug launch flags.
        var source = selected.Game() == title ? selected : edition;
        var profile = SeedProfile(edition) with { Defaults = Read(source) with { ExtraCheckpoints = false } };
        return Prepare(profile, [], ["--rejak-journey", id], ["-boot", "-fakeiso"], source);
    }

    public ProcessStartInfo PrepareReplay(Edition edition, string mission)
    {
        if (string.IsNullOrEmpty(mission) || mission.Length > 63 ||
            mission.Any(c => c is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '-')))
            throw new ArgumentException("Unknown mission.");
        var title = edition.Game();
        var preferences = Read(edition);
        var practice = new Profile(title.Label() + " replays", Path.Combine(_root,$".rejak-{title.Id()}-replays"),
            preferences, EngineDefaults:false, Strict:true, Game:title);
        List<string> flags = ["--rejak-replay",mission];
        if (preferences.ExtraCheckpoints) flags.Add("--rejak-checkpoints");
        return Prepare(practice, EditionFlags(edition), flags.ToArray(), BootArgs(edition), edition);
    }

    private static string[] EditionFlags(Edition edition) => edition switch
    {
        Edition.Reimagined => ["--reimagined-terrain"],
        Edition.Jak2Reimagined => [Jak2ReimaginedFlag],
        _ => []
    };

    private static string[] BootArgs(Edition edition) => edition == Edition.Reimagined
        ? ["-boot", "-fakeiso", "-reimagined"] : ["-boot", "-fakeiso"];

    /// <summary>Starts at one campaign checkpoint with the game's debug tools, in a profile of its own.</summary>
    public ProcessStartInfo PrepareDebug(string checkpoint)
    {
        if (!DebugCheckpoints.Contains(checkpoint))
            throw new ArgumentException("Unknown debug checkpoint.");
        return Prepare(DebugProfile, [], ["--rejak-debug", checkpoint], ["-boot", "-debug", "-fakeiso"]);
    }

    private Profile Jak2DebugProfile(bool reimagined) =>
        new("Jak II Debug Mode", Jak2DebugProfilePath, Defaults(Edition.Jak2),
            EngineDefaults: true, Strict: true, Game: GameTitle.Jak2, Jak2Enhanced: reimagined);

    public ProcessStartInfo PrepareJak2Debug(string checkpoint, bool reimagined = false, bool trial = false)
    {
        if (!Jak2Checkpoints.Contains(checkpoint))
            throw new ArgumentException("Unknown Jak II debug checkpoint.");
        if (trial && (!reimagined || !Jak2Checkpoints.TimeTrials.Spots.Any(spot => spot.Id == checkpoint)))
            throw new ArgumentException("Choose a Jak II Reimagined time trial.");
        var debug = Jak2DebugProfile(reimagined);
        string[] flags = trial ? ["--rejak-debug", checkpoint, "--rejak-trial"] : ["--rejak-debug", checkpoint];
        return Prepare(debug, reimagined ? [Jak2ReimaginedFlag] : [], flags, ["-boot", "-debug", "-fakeiso"]);
    }

    public ProcessStartInfo PrepareJak3Debug(string checkpoint)
    {
        if (!Jak3Checkpoints.Contains(checkpoint))
            throw new ArgumentException("Unknown Jak 3 debug checkpoint.");
        var debug = new Profile("Jak 3 Debug Mode", Jak3DebugProfilePath, Defaults(Edition.Jak3),
                                EngineDefaults: true, Strict: true, Game: GameTitle.Jak3);
        return Prepare(debug, [], ["--rejak-debug", checkpoint], ["-boot", "-debug", "-fakeiso"]);
    }

    private ProcessStartInfo Prepare(Profile profile, string[] first, string[] last, string[] game,
                                     Edition? useControlsFrom = null) => Guard(() =>
    {
        // Every check runs before the first write.
        if (installation.IsDownload && installation.HasSource(profile.Game) && !installation.IsCurrent(profile.Game))
            throw new IOException($"Choose {profile.Game.Label()} and select Play to finish setup.");
        if (profile.Game == GameTitle.Jak3 && installation.Jak3BuildIncomplete)
            throw new IOException("Jak 3 setup did not finish. Choose Play to rebuild from your saved disc.");
        var program = installation.GameProgram(profile.Game);
        var bin = Path.GetDirectoryName(program)!;
        var programs = program != installation.Game
            ? installation.Programs.Select(file => Path.Combine(bin, Path.GetFileName(file)))
            : installation.Programs;
        var missing = programs.Concat(RequiredFiles(profile.Game).Select(FromRoot)).Where(file => !HasContent(file))
            .Select(file => Path.GetRelativePath(installation.Home, file).Replace('\\', '/')).ToArray();
        if (missing.Length > 0)
        {
            var more = missing.Length > 3 ? $"\nand {missing.Length - 3} more" : "";
            throw new FileNotFoundException(
                $"Missing or empty game files:\n{string.Join('\n', missing.Take(3))}{more}\n" +
                (installation.IsDownload
                    ? "Unzip the ReJak download again, then restart ReJak."
                    : $"Build the game and import your {profile.Game.Label()} disc, then try again."));
        }

        var settings = Read(profile);
        if (ExtraRetries(profile, out _)) last = [.. last, "--rejak-checkpoints"];
        var look = LookOf(useControlsFrom is { } chosen ? ProfileOf(chosen) : profile, out _);
        if (look != Ps2Look.Off) last = [.. last, "--rejak-ps2-look", ((int)look).ToString(CultureInfo.InvariantCulture)];
        var input = SettingsFile(profile, "input-settings.json");
        CheckJson(input);
        CheckJson(SettingsFile(profile, "display-settings.json"));

        // A practice session follows the selected edition on each launch.
        // Only the isolated profile receives writes, even on a later retry.
        byte[]? controls = null;
        if (useControlsFrom is { } source)
        {
            if (!profile.Strict || source.Game() != profile.Game)
                throw new InvalidOperationException("Replays require a separate profile.");
            settings = profile.Defaults;
            var bindings = SettingsFile(ProfileOf(source), "input-settings.json");
            CheckJson(bindings);
            if (Exists(bindings)) controls = File.ReadAllBytes(bindings);
        }

        // An existing Faithful file is left as it is: its missing keys already mean the engine
        // defaults. The preview's defaults differ, so they have to be written out.
        if (!profile.EngineDefaults || !Exists(SettingsFile(profile, "pc-settings.gc")))
            Save(profile, settings);
        ShowOnDiscord(profile);
        if (useControlsFrom.HasValue || !Exists(input))
        {
            var original = Exists(input) ? File.ReadAllBytes(input) : null;
            var updated = controls ?? "{\n  \"keyboard_enabled\": true\n}\n"u8.ToArray();
            if (original is null || !original.AsSpan().SequenceEqual(updated))
                WriteFile(input, updated, original);
        }

        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = _root,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        string[] arguments =
        [
            .. first, "--game", profile.Game.Id(), "--proj-path", _root, "--config-path", profile.Folder, .. last, "--", .. game,
        ];
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        return start;
    });

    // Faithful matches the engine's own defaults (reset-* in pckernel-h.gc and pckernel-impl.gc).
    private static EditionSettings Defaults(Edition edition) => edition != Edition.Reimagined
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
        : settings.Saturation is < 0 or > 100 ? "Saturation must be from 0% to 100%."
        : settings.CameraDistance is < 0 or > 2 ? "Select Original, Far or Farther for camera distance."
        : !Enum.IsDefined(settings.Look) ? "Select Off, PS2 or PS2 + TV for PS2 look."
        : !(settings.Deadzone >= 0 && settings.Deadzone <= 1) ? "Stick deadzone must be from 0 to 1."
        : !float.IsFinite(settings.MouseX) || !float.IsFinite(settings.MouseY) ? "Mouse speed must be a number."
        : null;

    private static (string Key, string Value)[] Entries(EditionSettings settings, GameTitle game = GameTitle.Jak1) =>
    [
        ("fps", settings.Fps.ToString(CultureInfo.InvariantCulture)),
        ("msaa", settings.Msaa.ToString(CultureInfo.InvariantCulture)),
        ("color-saturation", settings.Saturation.ToString(CultureInfo.InvariantCulture)),
        ("vsync", Symbol(settings.VSync)),
        ("stick-deadzone", settings.Deadzone.ToString("F4", CultureInfo.InvariantCulture)),
        ("third-camera-h-inverted?", Symbol(settings.InvertCameraX)),
        (game != GameTitle.Jak1 ? "memcard-subtitles?" : "subtitles?", Symbol(settings.Subtitles)),
        ("camera-distance", settings.CameraDistance.ToString(CultureInfo.InvariantCulture)),
        ("smooth-movement?", Symbol(settings.SmoothMovement)),
        ("mouse-enabled?", Symbol(settings.Mouse)),
        ("mouse-camera?", Symbol(settings.MouseCamera)),
        ("mouse-xsens", settings.MouseX.ToString("F4", CultureInfo.InvariantCulture)),
        ("mouse-ysens", settings.MouseY.ToString("F4", CultureInfo.InvariantCulture)),
    ];

    // The game fills these in itself, so an older file only gains them once they differ.
    private static readonly HashSet<(string, string)> MouseDefaults =
        [.. Entries(Defaults(Edition.Faithful)).Where(entry => entry.Key.StartsWith("mouse-", StringComparison.Ordinal))];

    private static string Symbol(bool value) => value ? "#t" : "#f";

    // Older game builds reject unknown keys. Only write extensions when opted in.
    private static bool Omit(string key, EditionSettings settings) => key switch
    {
        "smooth-movement?" => !settings.SmoothMovement,
        "camera-distance" => settings.CameraDistance == 0,
        "color-saturation" => settings.Saturation == 100,
        _ => false
    };

    // fps comes first because loading it can turn vsync off. Resolution is left for the game to pick.
    private static byte[] NewSettingsFile(EditionSettings settings, GameTitle game) => Encoding.Latin1.GetBytes(
        $"(settings #x{SettingsVersion(game):X}\n" +
        string.Concat(Entries(settings, game).Where(entry => !Omit(entry.Key, settings) && !MouseDefaults.Contains(entry))
            .Select(entry => $"  ({entry.Key} {entry.Value})\n")) +
        "  (discord-rpc? #t)\n  )\n");

    private string FromRoot(string relative) => Path.GetFullPath(relative, _root);

    private static bool HasContent(string path)
    {
        var folder = new DirectoryInfo(Path.GetDirectoryName(path)!);
        return folder.Exists && folder.EnumerateFiles(Path.GetFileName(path)).Any(file => file.Length > 0);
    }

    private static string SettingsFile(Profile profile, string name) =>
        Path.Combine(profile.Folder, "OpenGOAL", profile.Game.Id(), "settings", name);

    private void CheckProfile(Profile owner)
    {
        if (!Directory.Exists(_root))
            throw new DirectoryNotFoundException($"The ReJak folder was not found: {_root}");
        var profile = owner.Folder;
        var game = Path.Combine(profile, "OpenGOAL", owner.Game.Id());
        foreach (var folder in new[]
                 {
                     profile, Path.Combine(profile, "OpenGOAL"), game, Path.Combine(game, "settings"),
                     Path.Combine(game, "saves"), Path.Combine(game, "trophies"),
                 })
        {
            if (File.Exists(folder))
                throw new IOException($"A file is blocking a player folder. Move or rename it: {folder}");
            // A link in either direction could merge the two profiles.
            if (new DirectoryInfo(folder).LinkTarget is not null)
                throw new IOException($"The {owner.Name} profile requires its own local folder. Check the link at {folder}");
        }
        if (owner.Strict)
            CheckForLinks(owner);
    }

    // Hard links have no reparse point. Match the native guard before creating any settings
    // so the launcher can name the exact file rather than reporting a generic process failure.
    [StructLayout(LayoutKind.Sequential)]
    private struct FileStandardInfo
    {
        public long AllocationSize;
        public long EndOfFile;
        public uint NumberOfLinks;
        public byte DeletePending;
        public byte Directory;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(Microsoft.Win32.SafeHandles.SafeFileHandle handle,
        int infoClass, out FileStandardInfo info, uint size);

    private static bool HasMultipleLinks(FileInfo file)
    {
        const int fileStandardInfo = 1;
        using var handle = File.OpenHandle(file.FullName, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        if (!GetFileInformationByHandleEx(handle, fileStandardInfo, out var info, (uint)Marshal.SizeOf<FileStandardInfo>()))
            throw new IOException($"Windows could not check this Debug Mode file for links: {file.FullName}",
                new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()));
        return info.NumberOfLinks != 1;
    }

    // Also inspect nested files and refuse all redirects, including junctions.
    private static void CheckForLinks(Profile owner)
    {
        var folder = new DirectoryInfo(owner.Folder);
        if (!folder.Exists)
            return;
        var everything = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false };
        var pending = new Stack<DirectoryInfo>([folder]);
        while (pending.TryPop(out var current))
        {
            Refuse(current);
            foreach (var item in current.EnumerateFileSystemInfos("*", everything))
            {
                Refuse(item);
                if (item is DirectoryInfo child)
                    pending.Push(child);
            }
        }

        void Refuse(FileSystemInfo item)
        {
            if ((item.Attributes & FileAttributes.ReparsePoint) != 0 ||
                (item is FileInfo file && OperatingSystem.IsWindows() && HasMultipleLinks(file)))
                throw new IOException($"The {owner.Name} profile cannot contain links. Check the link at {item.FullName}");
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
        throw new InvalidDataException(DamagedFile + path);
    }

    private const string DamagedFile = "This settings file is damaged. Repair or rename it, then try again: ";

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

        private readonly GameTitle _game;

        private Document(string path, byte[] bytes, GameTitle game) =>
            (_path, _text, _game) = (path, Encoding.Latin1.GetString(bytes), game);

        public static Document Parse(string path, byte[] bytes, GameTitle game)
        {
            var document = new Document(path, bytes, game);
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
            if (number >> 32 != SettingsVersion(_game) >> 32)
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
                Value(_game != GameTitle.Jak1 ? "memcard-subtitles?" : "subtitles?", defaults.Subtitles, Boolean),
                Value("third-camera-h-inverted?", defaults.InvertCameraX, Boolean),
                Value("vsync", defaults.VSync, Boolean),
                Value("smooth-movement?", defaults.SmoothMovement, Boolean),
                Value("camera-distance", defaults.CameraDistance, Integer),
                Value("color-saturation", defaults.Saturation, Integer),
                Value("mouse-enabled?", defaults.Mouse, Boolean),
                Value("mouse-camera?", defaults.MouseCamera, Boolean),
                // Its sign once made up for Camera X. The game now ignores it.
                // An early build also saved 0, which stops the mouse, so that counts as the default.
                Math.Abs(Value("mouse-xsens", defaults.MouseX, SignedNumber)) is >= 1 and var speed ? speed : defaults.MouseX,
                Value("mouse-ysens", defaults.MouseY, SignedNumber))
            {
                SwapTriggers = _game != GameTitle.Jak1 && Value("controller-swap-r1-r2?", false, Boolean),
            };
            return Problem(settings) is { } problem
                ? throw new InvalidDataException($"{problem} Correct this file, then try again: {_path}")
                : settings;
        }

        public byte[] Update(EditionSettings settings)
        {
            var current = Read(settings); // Missing keys read as the new value and are added below.
            var values = Entries(settings, _game);
            var old = Entries(current, _game);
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
                    if (MouseDefaults.Contains(values[i])) continue;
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

        /// <summary>Changes a key that is already in the file. A missing key keeps the game's default.</summary>
        public byte[] Set(string key, string value)
        {
            var result = new StringBuilder(_text);
            foreach (var entry in _entries.Where(entry => entry.Key == key && entry.Single).Reverse())
                result.Remove(entry.Start, entry.End - entry.Start).Insert(entry.Start, value);
            return Encoding.Latin1.GetBytes(result.ToString());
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

        private static float? SignedNumber(string text) =>
            float.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture,
                out var value) ? value : null;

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
            new(DamagedFile + _path);
    }
}
