using ReJak.Launcher;

static void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}

static void Reject(GameTitle game, byte[] raw)
{
    try { _ = new CampaignBank(game, raw); }
    catch (InvalidDataException) { return; }
    throw new Exception("Accepted a damaged save.");
}

static void Refuse(Action action)
{
    try { action(); }
    catch (Exception ex) when (ex is IOException or InvalidDataException) { return; }
    throw new Exception("Should have refused this import");
}

var scratch = Path.GetFullPath(Path.Combine("out", "atlas-checks", Guid.NewGuid().ToString("N")));
Directory.CreateDirectory(scratch);

var catalogs = Enum.GetValues<GameTitle>().ToDictionary(game => game, game =>
{
    var dir = Path.Combine(args[0], game.Id());
    var areas = AtlasIndex.Read(dir, game, true);
    Check(areas.All(a => File.Exists(Path.Combine(dir, a.Id + ".jpg"))), "Missing plate");
    foreach (var a in areas)
    {
        foreach (var m in a.Markers)
            Check(m.X >= a.Bounds[0] && m.Z >= a.Bounds[1] && m.X <= a.Bounds[0]+a.Bounds[2]
                  && m.Z <= a.Bounds[1]+a.Bounds[3], $"Marker outside {a.Title}");
    }
    if (game == GameTitle.Jak1)
    {
        var baseGame = AtlasIndex.Read(dir, game, false);
        Check(baseGame.Length == 16 && baseGame.Sum(a => a.Objectives.Length) == 101 &&
            baseGame.Sum(a => a.FlyCount) == 112 && baseGame.Sum(a => a.OrbCount) == 2000, "Jak 1 totals");
    }
    return areas;
});
foreach (var file in args.Skip(1))
{
    byte[] raw = File.ReadAllBytes(file);
    var game = Enum.GetValues<GameTitle>().Single(g => CampaignBank.Size(g) == raw.Length);
    var save = new CampaignBank(game, raw);
    save.CheckImportLayout();
    var journal = GameJournal.Read(Path.Combine(args[0],game.Id()));
    var profile = Path.Combine(scratch, Guid.NewGuid().ToString("N"));
    var plan = new SaveImport(file, game, journal, profile, true);
    Check(plan.Destination == 1 && !Directory.Exists(profile), "Preview touched profile");
    plan.Copy();
    var card = CampaignSlot.Folder(profile,game);
    var loaded = CampaignSlot.Read(card,game)[0];
    Check(loaded.Save?.Revision == save.Revision && File.ReadAllBytes(loaded.Source!).SequenceEqual(raw), "Bad copy");
    Refuse(plan.Copy);
    Refuse(() => new SaveImport(loaded.Source!, game, journal, profile, true));
    var second = new SaveImport(file, game, journal, profile, true);
    Check(second.Destination == 2, "Reusing first slot");
    File.WriteAllBytes(Path.Combine(card,"bank3.bin"),raw[..500]);
    Refuse(second.Copy);
    foreach (var name in new[]{"bank4.bin","bank7.bin"})
        File.WriteAllBytes(Path.Combine(card, name), raw);
    Refuse(() => new SaveImport(file, game, journal, profile, true));
    Check(File.ReadAllBytes(file).SequenceEqual(raw), "Source modified");
    var source = Path.Combine(profile,"selected.bin");
    File.WriteAllBytes(source,raw);
    var again = new SaveImport(source, game, journal, Path.Combine(profile,"test"), true);
    using (var changed = new FileStream(source,FileMode.Open,FileAccess.Write))
        changed.WriteByte((byte)(raw[0]^1));
    Refuse(again.Copy);
    Check(!Directory.Exists(Path.Combine(profile,"test")), "Unexpected copy");
    var progress = new AtlasProgress(game, catalogs[game], save);
    Check(progress.Consistent, $"Discrepancy in {file}");
    if (file.Contains("sweep-home") && file.EndsWith("bank1.bin"))
    {
        var bonus = catalogs[game].Single(a => a.IsBonus);
        Check(progress.Orbs(bonus) == 150 && progress.Flies(bonus) == 7 && progress.Cells(bonus) == 3,
              "Sunspire progress");
    }
    Check(save.Checkpoint.Length > 0, "Missing checkpoint");
    Reject(game, raw[..^1]);
    foreach (int index in new[] { 0, 4, 8, 1023, 1032, raw.Length / 2, raw.Length - 1 })
    {
        var changed = raw.ToArray();
        changed[index] ^= 1;
        Reject(game, changed);
    }
    Console.WriteLine($"{game} #{save.Revision} {save.Checkpoint} {save.Percent:F1}% | {save.Orbs} orbs, {save.Cells} cells, {save.Flies} flies, {save.Gems} gems");
}
