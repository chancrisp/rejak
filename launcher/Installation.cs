using System.IO;

namespace ReJak.Launcher;

public enum GameTitle { Jak1, Jak2, Jak3 }

public static class GameNames
{
    public static string Id(this GameTitle title) => title.ToString().ToLowerInvariant();
    public static string Label(this GameTitle title) => title switch
    {
        GameTitle.Jak1 => "Jak 1", GameTitle.Jak2 => "Jak II", GameTitle.Jak3 => "Jak 3",
        _ => throw new ArgumentOutOfRangeException(nameof(title)),
    };
}

/// <summary>
/// Where one copy of ReJak keeps its parts. A download has ReJak.exe at the top, with everything else in
/// bin, data and launcher. A project checkout uses its build folders.
/// </summary>
public sealed class Installation
{
    /// <summary>In data. The packaging script writes it, so it also marks a download.</summary>
    public const string BuildFile = "build-id.txt";

    /// <summary>
    /// In data. Names this build, then the earlier builds that differ from it only in game code.
    /// Their levels, textures and other converted files are still right.
    /// </summary>
    public const string CodeUpdateFile = "code-update.txt";

    private Installation() { }

    /// <summary>The top folder. Only used to name files in messages.</summary>
    public required string Home { get; init; }

    /// <summary>The project path given to the game and the importer. It holds their files and the disc data.</summary>
    public required string Project { get; init; }

    public required string Game { get; init; }
    public required string Importer { get; init; }

    /// <summary>The game and the DLLs it needs. A * in a file name matches any version.</summary>
    public required IReadOnlyList<string> Programs { get; init; }

    /// <summary>
    /// Holds the player's profiles. A download keeps them outside its own folder, so replacing or
    /// deleting that folder can't take the saves with it.
    /// </summary>
    public required string Profiles { get; init; }

    /// <summary>Identifies the packaged game files. Null in a checkout, where the developer decides when to rebuild.</summary>
    public string? Build { get; private init; }

    public bool IsDownload => Build is not null;

    /// <summary>Lettering, sounds and pictures made from the player's own copy of the game.</summary>
    public string Art => Path.Combine(Project, "out", "launcher");

    public string Work(GameTitle title) => Path.Combine(Project, "out", $"rejak-{title.Id()}");
    public bool HasSource(GameTitle title) =>
        File.Exists(Path.Combine(Project, "goal_src", title.Id(), "game.gp"));

    internal string AtlasReader => Path.Combine(Home, "bin", "rejak-atlas.exe");
    internal string AtlasRecipe(GameTitle title) => Path.Combine(Project, "atlas", title.Id() + ".json");
    internal bool IncludesAtlas => IsDownload && (File.Exists(Path.Combine(Home, "version.txt")) ||
        Directory.Exists(Path.Combine(Project, "atlas")) || File.Exists(AtlasReader));
    internal string BuildStamp(GameTitle title) => Path.Combine(Project, "out", title.Id(), "rejak-build.txt");

    internal bool IsCurrent(GameTitle title)
    {
        if (!IsDownload) return true;
        var stamp = BuildStamp(title);
        try { return !string.IsNullOrWhiteSpace(Build) && File.Exists(stamp) && File.ReadAllText(stamp).Trim() == Build; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>True when only the game code changed since this game was last built.</summary>
    internal bool OnlyCodeChanged(GameTitle title)
    {
        if (string.IsNullOrWhiteSpace(Build)) return false;
        try
        {
            var stamp = BuildStamp(title);
            var list = Path.Combine(Project, CodeUpdateFile);
            if (!File.Exists(stamp) || !File.Exists(list)) return false;
            var builds = File.ReadAllLines(list).Select(line => line.Trim()).Where(line => line.Length > 0).ToArray();
            return builds.Length > 1 && builds[0] == Build && builds.Skip(1).Contains(File.ReadAllText(stamp).Trim());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    internal string Jak3BuildState => Path.Combine(Work(GameTitle.Jak3), "game-build.state");

    // An older standalone build has no marker. Once this checkout starts an import,
    // startup files alone cannot prove the remaining levels finished compiling.
    internal bool Jak3BuildIncomplete
    {
        get
        {
            try { return File.Exists(Jak3BuildState) && File.ReadAllText(Jak3BuildState).Trim() != "complete"; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return true; }
        }
    }

    public string GameProgram(GameTitle title)
    {
        if (title == GameTitle.Jak1 || IsDownload) return Game;
        var side = Path.Combine(Work(title), "native", "bin", "ReJak.exe");
        // An older Jak 1 runtime does not implement the Jak 3 input or debug hooks.
        return title == GameTitle.Jak3 || File.Exists(side) ? side : Game;
    }

    /// <summary>Returns null when the launcher isn't in a complete download or checkout.</summary>
    public static Installation? Find(string launcherFolder)
    {
        var above = Path.GetFullPath(Path.Combine(launcherFolder, ".."));
        if (File.Exists(Path.Combine(above, "data", BuildFile)))
        {
            var saves = Environment.GetEnvironmentVariable("APPDATA");
            if (string.IsNullOrWhiteSpace(saves))
                saves = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Download(above, Path.Combine(saves, "ReJak"));
        }
        var root = Path.GetFullPath(Path.Combine(above, ".."));
        return File.Exists(Path.Combine(root, "CMakeLists.txt")) ? Checkout(root) : null;
    }

    public static Installation Download(string folder, string profiles)
    {
        var home = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var data = Path.Combine(home, "data");
        var game = Path.Combine(home, "ReJak.exe");
        return new()
        {
            Home = home,
            Project = data,
            Game = game,
            Importer = Path.Combine(home, "bin", "extractor.exe"),
            Programs = [game],
            Profiles = Path.GetFullPath(profiles),
            Build = File.ReadAllText(Path.Combine(data, BuildFile)).Trim(),
        };
    }

    public static Installation Checkout(string folder)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var bin = Path.Combine(root, "out", "build", "Release", "bin");
        // The game's direct DLL imports. FFmpeg puts its major version in the name.
        string[] libraries =
        [
            "SDL3.dll", "avcodec-*.dll", "avformat-*.dll", "avutil-*.dll", "common.dll", "discord-rpc.dll", "fmt.dll",
            "imgui.dll", "libcurl.dll", "libtinyfiledialogs.dll", "lzokay.dll", "mman.dll", "replxx.dll", "sqlite3.dll",
            "stb_image.dll", "tree-sitter.dll",
        ];
        var game = Path.Combine(bin, "ReJak.exe");
        return new()
        {
            Home = root,
            Project = root,
            Game = game,
            Importer = Path.Combine(bin, "extractor.exe"),
            Programs = [game, .. libraries.Select(name => Path.Combine(bin, name))],
            Profiles = root,
        };
    }
}
