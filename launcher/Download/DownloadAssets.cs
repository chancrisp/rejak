using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ReJak.Launcher;

// The map recipes contain source-defined room groups and text IDs. Resolve them
// against this player's own disc, including its actor IDs and level geometry.
internal sealed class DownloadAssets(Installation install, GameTitle game)
{
    sealed record Region(string Title, string[] Rooms, AtlasObjective[] Objectives);
    sealed record Recipe(Region[] Areas, GameJournal Journal, AtlasArea? Bonus);
    string Decomp => Path.Combine(install.Project, "decompiler_out", game.Id());
    string Fr3 => Path.Combine(install.Project, "out", game.Id(), "fr3");

    public async Task Build(Action<double> report, CancellationToken cancel)
    {
        if (!File.Exists(install.AtlasRecipe(game)) || !File.Exists(install.AtlasReader))
            throw new SetupException("Map setup files are missing", "Unzip the whole download again");
        try
        {
            var recipe = JsonSerializer.Deserialize<Recipe>(File.ReadAllBytes(install.AtlasRecipe(game)), AtlasIndex.Options)
                ?? throw new InvalidDataException("Empty map recipe.");
            var folder = Directory.CreateDirectory(Path.Combine(install.Art, "Atlas", game.Id())).FullName;
            var text = File.ReadAllText(Path.Combine(Decomp, "assets", "game_text.txt"));
            var phrases = new Dictionary<int, string>();
            foreach (Match match in Regex.Matches(text, @"\(#x([\da-f]+)\s+""([^""]+)""", RegexOptions.IgnoreCase))
                phrases[Convert.ToInt32(match.Groups[1].Value, 16)] = match.Groups[2].Value;
            string Label(string key)
            {
                var phrase = phrases[Convert.ToInt32(key, 16)];
                return game == GameTitle.Jak1 ? Regex.Replace(phrase.Trim(), @"\s+", " ")
                    : Regex.Replace(phrase, @"<[^>]+>|~-?\d+H", "");
            }

            var journal = recipe.Journal;
            foreach (var (mission, index) in journal.Missions.Select((m, i) => (m, i)))
                journal.Missions[index] = mission with { Name = Label(mission.Name) };
            DiscArt.WriteMenu(await ReadLevel("GAME", "--menu", cancel), game,
                Path.Combine(install.Art, "MenuArt", game.Id()), cancel);

            var areas = new List<AtlasArea>();
            async Task Draw(AtlasArea area, string[] rooms)
            {
                cancel.ThrowIfCancellationRequested();
                var plate = new AtlasPlate(game, area);
                foreach (var room in rooms)
                    plate.Add(await ReadLevel(room, "--triangles", cancel));
                plate.Save(Path.Combine(folder, area.Id + ".jpg"), cancel);
                areas.Add(area with { Bounds = plate.Bounds });
                report(.85 * areas.Count / (recipe.Areas.Length + (recipe.Bonus is null ? 0 : 1)));
            }

            foreach (var region in recipe.Areas)
            {
                var objectives = region.Objectives.Select(o => o with { Name = Label(o.Name) }).ToArray();
                var markers = region.Rooms.SelectMany(room => Points(room, objectives)).ToArray();
                await Draw(new(region.Rooms[0], region.Title, [], markers, objectives), region.Rooms);
                if (areas.Count == 2 && recipe.Bonus is { Id: "sunspire" } bonus)
                    await Draw(bonus, [bonus.Id]);
            }
            File.WriteAllBytes(Path.Combine(folder, "atlas.json"), JsonSerializer.SerializeToUtf8Bytes(areas, AtlasIndex.Options));
            File.WriteAllBytes(Path.Combine(folder, "journal.json"), JsonSerializer.SerializeToUtf8Bytes(journal));
            // Use the same checks as the Atlas and Replay pages before recording success.
            var chapters = ReplayLibrary.Open(game, AtlasIndex.Read(folder, game, true), GameJournal.Read(folder));
            var views = Directory.CreateDirectory(Path.Combine(install.Art, "Replay", game.Id())).FullName;
            var rooms = chapters.Select(c => ReplayLibrary.SceneRoom(game, c.Scene)).Distinct()
                .Where(room => !areas.Any(a => a.Id == room)).ToArray();
            for (int i = 0; i < rooms.Length; i++)
            {
                var room = rooms[i];
                AtlasPlate.Overview(room, await ReadLevel(room, "--triangles", cancel),
                    Path.Combine(views, room + ".jpg"), cancel);
                report(.85 + .15 * (i + 1) / rooms.Length);
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or JsonException or InvalidOperationException
            or ArgumentException or FormatException or OverflowException or KeyNotFoundException or IndexOutOfRangeException
            or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            Directory.CreateDirectory(Path.Combine(install.Project, "log"));
            File.WriteAllText(Path.Combine(install.Project, "log", "maps-" + game.Id() + ".log"), e.ToString());
            throw new SetupException("Maps and menus couldn't finish", $"Try again or check data/log/maps-{game.Id()}.log", e);
        }
    }

    static void CheckRoom(string room)
    {
        if (string.IsNullOrEmpty(room) || !room.All(char.IsAsciiLetterOrDigit))
            throw new InvalidDataException("Invalid map room.");
    }

    async Task<MemoryStream> ReadLevel(string room, string mode, CancellationToken cancel)
    {
        CheckRoom(room);
        cancel.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(install.AtlasReader)
        {
            WorkingDirectory = Fr3, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            ArgumentList = { room + ".fr3", mode },
        };
        using var reader = Process.Start(start) ?? throw new IOException("Map reader failed to start.");
        using var job = new JobObject();
        job.Add(reader);
        var bytes = new MemoryStream();
        try
        {
            await reader.StandardOutput.BaseStream.CopyToAsync(bytes, cancel);
            await reader.WaitForExitAsync(cancel);
            if (reader.ExitCode != 0 || bytes.Length == 0)
                throw new InvalidDataException($"Could not read {room}.fr3 ({reader.ExitCode}).");
            bytes.Position = 0;
            return bytes;
        }
        catch
        {
            job.Stop();
            bytes.Dispose();
            throw;
        }
    }

    // Mirrors points() in scripts/rejak/Build-Atlas.py. Actor IDs and task bits
    // must stay intact for campaign save comparisons, even when the UI rounds positions.
    IEnumerable<AtlasMarker> Points(string room, AtlasObjective[] objectives)
    {
        CheckRoom(room);
        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Decomp, "entities", room + "-actors.json")));
        if (json.RootElement.ValueKind == JsonValueKind.Null) yield break;
        foreach (var a in json.RootElement.EnumerateArray())
        {
            if (a.ValueKind != JsonValueKind.Object) continue;
            var type = a.GetProperty("etype").GetString()!;
            a.TryGetProperty("lump", out var data);
            JsonElement Field(string name) => data.ValueKind == JsonValueKind.Object &&
                data.TryGetProperty(name, out var value) ? value : default;
            var eco = Field("eco-info");
            int pickup = eco.ValueKind == JsonValueKind.Array && eco.GetArrayLength() >= 2 ? eco[0].GetInt32() : 0;
            AtlasMarker Point(AtlasKind kind, string name, int total = 1, int task = 0, int bit = 0,
                              JsonElement? location = null)
            {
                var position = location ?? a.GetProperty("trans");
                double Axis(int i) => Math.Round(position[i].GetDouble() / (location.HasValue ? 4096 : 1), 2);
                return new(kind, name, a.GetProperty("aid").GetInt32(), room, Axis(0), Axis(1), Axis(2), total, task, bit);
            }
            if (game == GameTitle.Jak1)
            {
                switch (type)
                {
                    case "money": yield return Point(AtlasKind.Loose, "Precursor Orb"); break;
                    case "crate" when pickup == 5:
                        yield return Point(AtlasKind.Container, "Orb crate", eco[1].GetInt32()); break;
                    case "crate" when pickup == 8:
                        int packed = eco[1].GetInt32();
                        yield return Point(AtlasKind.Fly, "Scout Fly box", task: packed & 65535, bit: packed >> 16); break;
                    case "sunken-pipegame":
                        for (int bit = 0; bit < 2; bit++)
                            yield return Point(AtlasKind.Fly, "Scout Fly in a pipe", task: 49, bit: bit,
                                               location: Field("path")[2 * (bit + 1)]);
                        break;
                    case "orb-cache-top":
                        yield return Point(AtlasKind.Cache, "Blue eco cache", Field("orb-cache-count").GetInt32()); break;
                    case "plant-boss":
                        yield return Point(AtlasKind.Container, "Dark Eco Plant", Field("extra-count")[1].GetInt32()); break;
                    case "gnawer" when Field("extra-count").ValueKind == JsonValueKind.Array:
                        yield return Point(AtlasKind.Gnawer, "Gnawing Lurker", Field("extra-count")[1].GetInt32()); break;
                    case "fuel-cell":
                        int task = a.GetProperty("game_task").GetInt32();
                        yield return Point(AtlasKind.Cell, objectives.Single(o => o.Task == task).Name, task: task); break;
                }
            }
            else if (type == "skill" && !(Field("kill-mask") is { ValueKind: JsonValueKind.Number } mask && mask.GetInt32() == 32768))
                yield return Point(AtlasKind.Loose, "Precursor Orb");
            else if (pickup == (game == GameTitle.Jak2 ? 22 : 24))
            {
                var name = type.Contains("basket") ? "Market basket" : type.Contains("sack") ? "Market sack"
                    : type.Contains("urn") ? "Urn" : Field("crate-type").ToString() switch
                    {
                        "'metal" => "Metal crate", "'blue" => "Blue crate", _ => "Orb crate"
                    };
                yield return Point(AtlasKind.Container, name, eco[1].GetInt32());
            }
        }
    }
}
