using System.Reflection;
using ReJak.Launcher;

static void Check(bool value, string message)
{
    if (!value) throw new InvalidOperationException(message);
}

var content = Path.GetFullPath(args.First());
var root = Path.Combine(AppContext.BaseDirectory,"scratch",Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var install = Installation.Checkout(root);
var store = new EditionStore(install);
void Seed(string name, string data = "fixture")
{
    var file = Path.GetFullPath(name,root);
    Check(file.StartsWith(root + Path.DirectorySeparatorChar),"Test path outside scratch");
    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    File.WriteAllText(file,data);
}

var files = typeof(EditionStore).GetMethod("RequiredFiles", BindingFlags.NonPublic | BindingFlags.Static)!;
foreach (var game in Enum.GetValues<GameTitle>())
{
    foreach (string file in (string[])files.Invoke(null,[game])!) Seed(file);
    var bin = game == GameTitle.Jak1 ? Path.GetDirectoryName(install.Game)! : Path.Combine(install.Work(game),"native","bin");
    foreach (var file in install.Programs) Seed(Path.Combine(bin,Path.GetFileName(file).Replace("*","61")));
}

var original = store.Read(Edition.Jak2);
Check(!original.ExtraCheckpoints && !store.Read(Edition.Jak2Reimagined).ExtraCheckpoints, "Retry default");
store.Save(Edition.Jak2Reimagined,store.Read(Edition.Jak2Reimagined) with { ExtraCheckpoints = true });
Check(!store.Read(Edition.Jak2).ExtraCheckpoints && store.Read(Edition.Jak2Reimagined).ExtraCheckpoints,"Edition preferences crossed");
if (args.Contains("--seed"))
{
    foreach (var file in new[]{"jak1/iso/VI1.DGO", "jak1/fr3/village1.fr3", "jak2/iso/RUI.DGO",
        "jak2/iso/SAG.DGO", "jak2/fr3/ruins.fr3", "jak2/fr3/sagehut.fr3", "jak3/iso/WASALL.DGO",
        "jak3/iso/TEMX.DGO", "jak3/iso/TEMA.DGO", "jak3/fr3/templex.fr3", "jak3/fr3/templea.fr3"})
        Seed(Path.Combine("out",file));

    var journey = Path.Combine(root,".rejak-journey");
    void Mark(string name, int part, int branch) =>
        Seed(Path.Combine(journey,$"{name}-{part}.seed"), $"rejak-seed 1 {part} {branch}\n");
    void Locked(SeedChapter chapter)
    {
        try { store.PrepareSeed(chapter, Edition.Faithful); }
        catch (InvalidOperationException) { return; }
        throw new Exception($"Chapter {chapter} was unlocked too early.");
    }
    void Launch(SeedChapter chapter, GameTitle title, string id, Edition from)
    {
        var start = store.PrepareSeed(chapter, from);
        string[] flags = ["--game",title.Id(),"--proj-path",root,"--config-path",journey,"--rejak-journey",id,
                          "--","-boot","-fakeiso"];
        Check(start.FileName == install.GameProgram(title) && start.ArgumentList.SequenceEqual(flags), $"Bad launch for {id}");
        var controls = Path.Combine(journey,"OpenGOAL",title.Id(),"settings","input-settings.json");
        Check(File.Exists(controls), "Missing isolated controls");
        if (title == from.Game())
            Check(File.ReadAllText(controls).Contains($"\"test\":{(int)from}"),"Bindings lost");
    }
    var originals = new Dictionary<string,byte[]>();
    foreach (var edition in Enum.GetValues<Edition>())
    {
        var card = Path.Combine(store.ProfilePath(edition),"OpenGOAL",edition.Game().Id());
        Seed(Path.Combine(card,"settings","input-settings.json"), $"{{\"test\":{(int)edition}}}");
        Seed(Path.Combine(card,"saves","campaign.bin"), "existing save");
        foreach(var file in Directory.EnumerateFiles(card,"*",SearchOption.AllDirectories))
            originals[file] = File.ReadAllBytes(file);
    }
    Check(store.ReadSeedProgress() == default, "New campaign state");
    Locked(SeedChapter.SunTree);
    Locked(SeedChapter.RainChamber);
    Check(!Directory.Exists(journey), "Reading progress wrote files");
    Launch(SeedChapter.Sandover,GameTitle.Jak1,"sandover",Edition.Reimagined);
    Mark("rain",2,2);
    Locked(SeedChapter.RainChamber);
    Mark("sun",1,1);
    Check(store.ReadSeedProgress() == new SeedProgress(1,0), "Orphaned key");
    Launch(SeedChapter.SunTree,GameTitle.Jak2,"dead-town-sun",Edition.Jak2Reimagined);
    Locked(SeedChapter.RainTree);
    Locked(SeedChapter.SunChamber);
    Mark("sun",2,1);
    Launch(SeedChapter.SunChamber,GameTitle.Jak3,"temple-sun",Edition.Faithful);
    Mark("sun",3,1);
    Mark("rain",1,2);
    Launch(SeedChapter.RainTree,GameTitle.Jak2,"dead-town-rain",Edition.Jak3);
    Launch(SeedChapter.RainChamber,GameTitle.Jak3,"temple-rain",Edition.Jak3);
    Mark("rain",3,2);
    Launch(SeedChapter.Sandover,GameTitle.Jak1,"sandover",Edition.Jak2);
    Check(store.ReadSeedProgress() == new SeedProgress(3,3), "Replaying lost an ending");
    Check(originals.All(pair => File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value)), "Changed a campaign file");
    Mark("sun",2,2);
    try { store.ReadSeedProgress(); }
    catch (InvalidDataException)
    {
        Console.WriteLine("The Last Seed launch, progress, invalid marker and isolation checks passed.");
        return;
    }
    throw new InvalidOperationException("Read a marker for the wrong path");
}
foreach (var edition in Enum.GetValues<Edition>())
{
    var title = edition.Game();
    var id = title.Id();
    var dir = Path.Combine(content,"Atlas",id);
    var atlas = AtlasIndex.Read(dir,title,edition == Edition.Reimagined);
    var options = ReplayLibrary.Open(title,atlas,GameJournal.Read(dir));
    Check(options.All(c => File.Exists(ReplayLibrary.SceneFile(content,title,c.Scene))),"Missing chapter art");
    Check(options.Select(c => ReplayLibrary.SceneFile(content,title,c.Scene)).Distinct().Count() == options.Length,
        "Two chapters use the same scene");
    Check(options.Any(c => c.Scene=="sunspire") == (edition == Edition.Reimagined),"Wrong Sunspire edition");
    var choices = options.SelectMany(c => c.Entries).ToArray();
    var card = Path.Combine(store.ProfilePath(edition),"OpenGOAL",id);
    string input = Path.Combine(card,"settings","input-settings.json");
    Seed(input,"{\"keyboard_enabled\":true,\"test\":"+(int)edition+"}");
    Seed(Path.Combine(card,"saves","campaign.bin"),"do not touch");
    var settings = store.Read(edition) with { MouseX = 18 + (int)edition };
    store.Save(edition,settings);
    var snapshot = Directory.EnumerateFiles(card,"*",SearchOption.AllDirectories).ToDictionary(f=>f,File.ReadAllBytes);
    var use = choices[^1];
    var start = store.PrepareReplay(edition,use.Id);
    var replay = Path.Combine(root,$".rejak-{id}-replays");
    var path = Path.Combine(replay,"OpenGOAL",id,"settings");
    var extra = edition == Edition.Jak2Reimagined;
    List<string> expected = [];
    if (extra) expected.Add("--jak2-reimagined");
    if (edition == Edition.Reimagined) expected.Add("--reimagined-terrain");
    expected.AddRange(["--game",id,"--proj-path",root,"--config-path",replay,"--rejak-replay",use.Id]);
    if (extra) expected.Add("--rejak-checkpoints");
    expected.AddRange(["--","-boot","-fakeiso"]);
    if (edition == Edition.Reimagined) expected.Add("-reimagined");
    Check(start.ArgumentList.SequenceEqual(expected) && start.FileName == install.GameProgram(title),"Incorrect replay command "+edition);
    Check(File.ReadAllText(Path.Combine(path,"input-settings.json"))==File.ReadAllText(input),"Input mismatch");
    Check(File.ReadAllText(Path.Combine(path,"pc-settings.gc")).Contains("(mouse-xsens "+(18+(int)edition)+".0000)"),"Camera mismatch");
    Check(snapshot.All(p => p.Value.SequenceEqual(File.ReadAllBytes(p.Key))) &&
        Directory.EnumerateFiles(card,"*",SearchOption.AllDirectories).Count()==snapshot.Count,"Campaign changed");
    var normal = store.Prepare(edition);
    Check(normal.ArgumentList.Contains("--rejak-checkpoints")==extra && !normal.ArgumentList.Contains("--rejak-replay"),"Campaign switches");
    Console.WriteLine($"{edition}  {choices.Length} choices, {choices.Count(m=>m.Boss)} bosses, isolated launch");
}
foreach (var malformed in new[] { "", "Bad", "..", "city/start", "a b", new string('a',64) })
{
    try { store.PrepareReplay(Edition.Jak2,malformed); }
    catch (ArgumentException) { continue; }
    throw new InvalidOperationException("Malformed replay ID accepted");
}
Console.WriteLine("Replay launch checks passed.");
