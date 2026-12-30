using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace ReJak.Launcher;

/// <summary>
/// Copies each campaign's complete saves folder to a dated folder in its own profile.
/// Each slot alternates between two bank files, so the folder is only useful as a complete set.
/// Backups are exact copies. Nothing here checks whether the game can load them.
/// </summary>
public static class FaithfulBackups
{
    // A full set of eight banks uses about 528 KiB. Bound memory and open
    // handles even when someone puts unrelated files in a player folder.
    private const int MaxEntries = 512;
    private const int MaxBytes = 32 * 1024 * 1024;

    private sealed record SaveFile(string RelativePath, byte[] Content, DateTime Modified);

    /// <summary>
    /// Call only while the game is closed. Returns the new backup folder, or null when there are no saves
    /// or an identical backup already exists. Existing backups are never changed or removed.
    /// Expected failures are IOException, or ArgumentException for a path that is not the Faithful profile.
    /// </summary>
    public static string? Capture(string profilePath) => Capture(profilePath, ".rejak-player", "jak1");

    public static string? CaptureJak2(string profilePath) => Capture(profilePath, ".rejak-jak2-player", "jak2");
    public static string? CaptureJak2Reimagined(string profilePath) => Capture(profilePath, ".rejak-jak2-reimagined", "jak2");
    public static string? CaptureJak3(string profilePath) => Capture(profilePath, ".rejak-jak3-player", "jak3");

    private static string? Capture(string profilePath, string expected, string game)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profilePath);
        var profile = Path.TrimEndingDirectorySeparator(Path.GetFullPath(profilePath));
        if (!Path.IsPathFullyQualified(profilePath) ||
            !Path.GetFileName(profile).Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Save backups require the {expected} profile: {profilePath}", nameof(profilePath));
        try
        {
            return CaptureProfile(profile, game);
        }
        catch (UnauthorizedAccessException e)
        {
            throw new IOException($"Windows denied access while backing up the saves. {e.Message}", e);
        }
    }

    private static string? CaptureProfile(string profile, string game)
    {
        var prefix = $"{game}-saves-";
        var saves = profile;
        if (!FolderExists(saves))
            return null;
        foreach (var name in new[] { "OpenGOAL", game, "saves" })
        {
            saves = Path.Combine(saves, name);
            if (!FolderExists(saves))
                return null;
        }

        var files = ReadTree(saves);
        if (files.All(file => file.Content.Length == 0))
            return null;

        var hash = Hash(files);
        var backups = Path.Combine(profile, "backups");
        if (FolderExists(backups))
        {
            // The name only narrows the search. An altered backup must not count as a copy of these saves.
            if (Directory.EnumerateDirectories(backups, $"{prefix}*-{hash[..12]}").Any(folder => Matches(folder, hash)))
                return null;
        }
        else
        {
            Directory.CreateDirectory(backups);
        }

        var time = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff", CultureInfo.InvariantCulture);
        var id = Guid.NewGuid().ToString("N");
        var target = Path.Combine(backups, $"{prefix}{time}-{id[..8]}-{hash[..12]}");
        var partial = Path.Combine(backups, $"incomplete-{id}");
        // Failed writes stay explicitly incomplete. Never traverse or delete
        // anything on an error path, and never consider these for deduplication.
        Directory.CreateDirectory(partial);
        foreach (var file in files)
            WriteCopy(Path.Combine(partial, file.RelativePath), file);
        if (!Matches(partial, hash))
            throw new IOException($"The save backup could not be verified: {backups}");
        Directory.Move(partial, target);
        return target;
    }

    /// <summary>Unlike Directory.Exists, reports denied access, links and blocking files instead of hiding them.</summary>
    private static bool FolderExists(string path)
    {
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(path);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        RejectLink(path, attributes);
        if (!attributes.HasFlag(FileAttributes.Directory))
            throw new IOException($"A file is blocking a player folder. Move or rename it: {path}");
        return true;
    }

    private static void RejectLink(string path, FileAttributes attributes)
    {
        if (attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException($"Save backups require local files and folders. Check for links or cloud placeholders: {path}");
    }

    private static List<SaveFile> ReadTree(string root)
    {
        var open = new List<(string Path, FileStream Stream)>();
        int entries = 0;
        long bytes = 0;
        try
        {
            // Every file stays open, and closed to writers, until all are read. The banks then belong together.
            OpenFiles(root);
            return open.Select(file =>
            {
                var content = new byte[file.Stream.Length];
                file.Stream.ReadExactly(content);
                return new SaveFile(Path.GetRelativePath(root, file.Path), content, File.GetLastWriteTimeUtc(file.Path));
            }).OrderBy(file => file.RelativePath, StringComparer.Ordinal).ToList();
        }
        finally
        {
            foreach (var file in open)
                file.Stream.Dispose();
        }

        void OpenFiles(string folder)
        {
            if (!FolderExists(folder))
                throw new DirectoryNotFoundException($"A folder disappeared during the save backup: {folder}");
            foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
            {
                if (++entries > MaxEntries)
                    throw new IOException($"More than {MaxEntries} items. Check for unrelated files in {root}");
                RejectLink(entry.FullName, entry.Attributes);
                if (entry is DirectoryInfo)
                    OpenFiles(entry.FullName);
                else
                {
                    open.Add((entry.FullName, new FileStream(entry.FullName, FileMode.Open, FileAccess.Read, FileShare.Read)));
                    bytes += open[^1].Stream.Length;
                    if (bytes > MaxBytes)
                        throw new IOException($"Saves exceed {MaxBytes / 1024 / 1024} MiB. Check for unrelated files in {root}");
                }
            }
        }
    }

    private static string Hash(List<SaveFile> files)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var file in files)
        {
            Append(Encoding.UTF8.GetBytes(file.RelativePath));
            Append(file.Content);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());

        // Lengths keep different names and contents from joining into the same bytes.
        void Append(byte[] bytes)
        {
            var length = new byte[8];
            BinaryPrimitives.WriteInt64LittleEndian(length, bytes.Length);
            hash.AppendData(length);
            hash.AppendData(bytes);
        }
    }

    // An unreadable backup counts as different, so a fresh copy is made beside it.
    private static bool Matches(string folder, string hash)
    {
        try
        {
            return Hash(ReadTree(folder)) == hash;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void WriteCopy(string path, SaveFile file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(file.Content);
            stream.Flush(true);
        }
        // Not marked read-only: a restored copy would then stop the game from saving.
        File.SetLastWriteTimeUtc(path, file.Modified);
    }
}
