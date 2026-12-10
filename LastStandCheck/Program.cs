using System.Diagnostics;
using HarmonyLib;
using LastStand;
using BodyPatches = LastStand.Patches;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Population;

// The game folder: MEITOU_GAME_DIR, else the one this check was built against (each layout's build is checked against its own game: the
// newest folder the launcher installed may be the other layout), else the newest version the launcher installed.
string meitou = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Meitou");
string? builtFor = typeof(Program).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
    .Cast<System.Reflection.AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "GameDir")?.Value;
string gameDir = Environment.GetEnvironmentVariable("MEITOU_GAME_DIR") is { Length: > 0 } fromEnv ? fromEnv
    : builtFor is { Length: > 0 } && Directory.Exists(builtFor) ? builtFor
    : Directory.GetDirectories(Path.Combine(meitou, "versions")).Order(StringComparer.OrdinalIgnoreCase).Last();
Console.WriteLine($"game: {gameDir} (Last Stand {Layout.Name} build)");
AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
{
    string f = Path.Combine(gameDir, new System.Reflection.AssemblyName(e.Name).Name + ".dll");
    return File.Exists(f) ? System.Reflection.Assembly.LoadFrom(f) : null;
};
int failures = 0;
void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) failures++; }
string command = args.FirstOrDefault() ?? "hooks";

if (command == "hooks")
{
    // Every member Last Stand needs, found by name in the real DLLs, and every Harmony patch applied for real (Harmony refuses a patch whose
    // parameters don't match), then removed: what would otherwise only show in game as an error line.
    System.Reflection.Assembly.LoadFrom(Path.Combine(gameDir, "MeitouClient.dll"));
    Check(!BodyPatches.Missing().Any(), $"body members found ({string.Join(", ", BodyPatches.Targets.Select(t => t.Type.Name + "." + t.Method))})");
    var harmony = new Harmony("laststand.check");
    try { harmony.PatchAll(typeof(LastStandMod).Assembly); Check(true, "body patches applied (Die, Decapitate, BeingEaten)"); }
    catch (Exception e) { Check(false, $"body patches: {e.GetBaseException().Message}"); }
    Host.Find();
    Check(!Host.Missing().Any(), $"host members: {Host.Status}");
    var news = Host.NewsTarget();
    Check(news is not null, "WorldNews.Pump found (the once-a-frame hook)");
    if (news is not null)
        try { harmony.Patch(news, postfix: new HarmonyMethod(typeof(HostFrame), nameof(HostFrame.Postfix))); Check(true, "frame postfix applied"); }
        catch (Exception e) { Check(false, $"frame postfix: {e.GetBaseException().Message}"); }
    var key = typeof(LastStandMod).Assembly.GetType("LastStand.Keys")!.GetMethod("Target", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, null) as System.Reflection.MethodBase;
    Check(key is not null, "PlayerInterface.UiKey(Key, bool, bool) found");
    if (key is not null)
        try { harmony.Patch(key, prefix: new HarmonyMethod(typeof(LastStandMod).Assembly.GetType("LastStand.Keys")!.GetMethod("Prefix", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!)); Check(true, "key prefix applied"); }
        catch (Exception e) { Check(false, $"key prefix: {e.GetBaseException().Message}"); }
    Console.WriteLine($"patched: {string.Join(", ", harmony.GetPatchedMethods().Select(m => $"{m.DeclaringType?.Name}.{m.Name}"))}");
    harmony.UnpatchAll("laststand.check");
    // The settings page takes every setting (the game refuses the whole mod for one bad one).
    try
    {
        var group = (Meitou.Modding.ModSettingsGroup)Activator.CreateInstance(typeof(Meitou.Modding.ModSettingsGroup),
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, ["LastStand", "Last Stand", new SettingsPage()], null)!;
        Check(group.Settings.Count == 11, $"settings page: {group.Settings.Count} settings: {string.Join(" | ", group.Settings.Select(s => $"{s.Label} [{s.Kind}{(s.Kind == Meitou.Modding.ModSettingKind.List ? ": " + string.Join("/", s.Options) : s.Kind == Meitou.Modding.ModSettingKind.Slider ? $" {s.Min}-{s.Max}" : "")}]"))}");
    }
    catch (Exception e) { Check(false, $"settings page refused: {e.GetBaseException().Message}"); }
}
else if (command == "towns" || command == "why")
{
    var clock = Stopwatch.StartNew();
    var install = GameInstall.Open(Environment.GetEnvironmentVariable("KENSHI_DIR") ?? @"E:\SteamLibrary\steamapps\common\Kenshi");
    var db = GameCalls.LoadDatabase(LoadOrder.FromInstall(install));
    var levels = WorldLevelData.Load(install, includeInteriors: true);
    var layouts = new BuildingLayouts(db, levels.Interiors);
    ResidentRuins.Apply(db, levels, layouts);
    var buildings = TownBuildings.Build(db, levels, layouts, (x, z) => 0f);
    var data = PopulationData.Create(db, levels.Towns().ToList(), buildings: buildings, roads: levels.Roads(), townZones: levels.TownZones(), level: levels.Level);
    Console.WriteLine($"world as at boot: {db.Records.Count:N0} records, {data.Sites.Count} towns, {db.Files.Count} files ({clock.ElapsedMilliseconds} ms)");
    int player = data.PlayerFaction;
    string? playerId = player >= 0 ? data.Factions[player].Id : null;
    if (command == "why")
    {
        // why <town> <race>: every dialogue chain the race rule matched, with the line's conditions.
        string townName = args[1], raceName = args[2];
        var site = data.Sites.First(x => x.Town.Name.Equals(townName, StringComparison.OrdinalIgnoreCase));
        var race = db.OfType(Rec.Race).First(r => r.Name.Equals(raceName, StringComparison.OrdinalIgnoreCase));
        int f = site.Index < data.SiteFactions.Count ? data.SiteFactions[site.Index] : -1;
        var templates = ResidentHomes.Assign(db, site.Town, f >= 0 ? data.Factions[f] : null, site.Buildings, playerId).Select(h => h.Template).ToList();
        foreach (var link in site.Town.RoamingSquads.Concat(site.Town.BarSquads).Concat(site.Town.Residents))
            if (db.Find(link.Id) is { Type: Rec.SquadTemplate } r) templates.Add(SquadTemplate.From(r));
        int shown = 0;
        string? ownId = f >= 0 ? data.Factions[f].Id : null;
        var ownRaces = f >= 0 ? data.Factions[f].Races.Select(r => r.Id).ToList() : [];
        Console.WriteLine($"town faction {(f >= 0 ? data.Factions[f].Name : "none")}, own races {string.Join(",", ownRaces.Select(x => db.Find(x)?.Name))}");
        foreach (var t in templates.Where(t => t.Faction is null || t.Faction == ownId).DistinctBy(t => t.Id))
        {
            var members = new List<(string Id, bool Leader)>();
            if (t.Leader is { } leader) members.Add((leader.Id, true));
            members.AddRange(t.Squad.Concat(t.Squad2).Select(m => (m.Id, false)));
            foreach (var (id, isLeader) in members.Distinct())
                foreach (var root in data.Dialogue.SetFor(id, t.Id, isLeader, false, false).For(RaceRules.SeeNeutral))
                    Walk(root, false, true, 0, $"{t.Name} / {db.Find(id)?.Name}");
        }
        void Walk(Meitou.Data.Gameplay.Dialogue.DialogueNode n, bool limited, bool ownToo, int depth, string path)
        {
            if (depth > 12 || shown > 25) return;
            if (n.TargetRace.Count > 0)
            {
                if (!data.Dialogue.RaceMatches(race.StringId, n.TargetRace)) return;
                limited = true;
                ownToo = ownToo && ownRaces.Any(o => data.Dialogue.RaceMatches(o, n.TargetRace));
            }
            var bad = n.Effects.Where(e => e.Action is 6 or 21 or 47 or 55).ToList();
            if (limited && !ownToo && bad.Count > 0)
            {
                shown++;
                Console.WriteLine($"{path} :: {n.Record.Name} ({n.StringId}) effects [{string.Join(",", bad.Select(e => e.Action))}] targetRace [{string.Join(",", n.TargetRace.Select(x => db.Find(x)?.Name))}] "
                    + $"conds [{string.Join(";", n.Conditions.Select(c => $"c{c.Condition} cmp{c.CompareBy} who{c.Who} v{c.Value}"))}] targetFaction [{string.Join(",", n.TargetFaction.Select(x => db.Find(x)?.Name))}] "
                    + $"text \"{n.Texts.FirstOrDefault()}\"");
            }
            string F(IReadOnlySet<string> set) => string.Join(",", set.Select(x => db.Find(x)?.Name ?? x));
            string filters = $"[my {F(n.MyFaction)} | intown {F(n.InTownOf)} | target {F(n.TargetFaction)} | pkg {F(n.HasPackage)} | myrace {F(n.MyRace)} | char {F(n.IsCharacter)} | ws {string.Join(",", n.WorldStates.Select(w => db.Find(w.Id)?.Name + "=" + w.Value))} | conds {string.Join(";", n.Conditions.Select(c => $"c{c.Condition}/{c.CompareBy}/{c.Who}/{c.Value}"))}]";
            foreach (var c in n.Children) Walk(c, limited, ownToo, depth + 1, path + " > " + n.Record.Name + filters);
        }
        Console.WriteLine($"{shown} matching line(s)");
        return 0;
    }
    var kinds = data.Sites.Where(s => s.Town.Type is TownType.Town or TownType.Village).ToList();
    var welcoming = kinds.Where(s => Destinations.Welcoming(data, s.Index < data.SiteFactions.Count ? data.SiteFactions[s.Index] : -1, player)).ToList();
    Console.WriteLine($"towns and villages: {kinds.Count}; welcoming at the start relations: {welcoming.Count}");
    Check(welcoming.Count > 10, "more than ten welcoming towns at the start");
    foreach (var name in new[] { "Southern Hive", "Gryfs Drug Farm", "Squin", "The Hub", "Admag", "Stack", "Mongrel", "World's End" })
    {
        var hits = data.Sites.Where(s => s.Town.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var s in hits)
        {
            int f = s.Index < data.SiteFactions.Count ? data.SiteFactions[s.Index] : -1;
            string fname = f >= 0 ? data.Factions[f].Name : "none";
            Console.WriteLine($"   {s.Town.Name,-18} {s.Town.Type,-8} faction {fname,-24} rel {(f >= 0 && player >= 0 ? data.Relations.Get(f, player) : float.NaN),6:0} welcoming {Destinations.Welcoming(data, f, player)}, bar {new RaceRules(data).HasBar(s, s.Town, f, playerId, RaceRules.Buildings(s))}");
        }
    }
    // Race rules: for every race a player character can be, which welcoming towns turn them away.
    var races = new RaceRules(data);
    int bars = welcoming.Count(s => races.HasBar(s, s.Town, s.Index < data.SiteFactions.Count ? data.SiteFactions[s.Index] : -1, playerId, RaceRules.Buildings(s)));
    Console.WriteLine($"welcoming towns with a bar: {bars} of {welcoming.Count}");
    Check(bars > welcoming.Count / 3, "a good share of the welcoming towns have a bar");
    var playable = db.OfType(Rec.Race).Where(r => r.GetBool("playable")).ToList();
    if (playable.Count == 0) playable = [.. db.OfType(Rec.Race)];
    clock.Restart();
    var byRace = new Dictionary<string, List<string>>();
    foreach (var race in playable)
    {
        var bad = new List<string>();
        foreach (var s in welcoming)
        {
            int f = s.Index < data.SiteFactions.Count ? data.SiteFactions[s.Index] : -1;
            if (f != player && races.Unwelcome(s, s.Town, f, race.StringId, playerId, RaceRules.Buildings(s))) bad.Add(s.Town.Name);
        }
        byRace[race.Name] = bad;
    }
    Console.WriteLine($"race rules: {playable.Count} playable races x {welcoming.Count} towns in {clock.ElapsedMilliseconds} ms");
    foreach (var (race, bad) in byRace.OrderByDescending(p => p.Value.Count))
        Console.WriteLine($"   {race,-26} turned away by {bad.Count,3}: {string.Join(", ", bad.Distinct().Take(12))}{(bad.Count > 12 ? ", ..." : "")}");
    var green = byRace.FirstOrDefault(p => p.Key.StartsWith("Greenlander", StringComparison.OrdinalIgnoreCase));
    var shek = byRace.FirstOrDefault(p => p.Key.Equals("Shek", StringComparison.OrdinalIgnoreCase));
    var skeleton = byRace.FirstOrDefault(p => p.Key.StartsWith("Skeleton", StringComparison.OrdinalIgnoreCase));
    Check(green.Value is { } g && !g.Contains("Admag") && !g.Contains("Blister Hill"), "a Greenlander is welcome in Holy Nation towns");
    Check(shek.Value is { } sk && (sk.Contains("Blister Hill") || sk.Contains("Bad Teeth") || sk.Contains("Rebirth") || sk.Contains("Admag")), "a Shek is turned away by Holy Nation towns");
    Check(skeleton.Value is { } sl && sl.Count > 0, "a Skeleton is turned away somewhere");
    // Order: the nearest town with a bar first, random among towns, the outpost first only when asked.
    var from = welcoming.First(s => s.Town.Name.Contains("Hub", StringComparison.OrdinalIgnoreCase)).Position;
    var places = welcoming.Select(s => new Destination($"town:{s.Index}", s.Town.Name, s.Position,
        System.Numerics.Vector2.Distance(new(from.X, from.Z), new(s.Position.X, s.Position.Z)), s.Town.Type == TownType.Village ? PlaceKind.Village : PlaceKind.Town,
        races.HasBar(s, s.Town, s.Index < data.SiteFactions.Count ? data.SiteFactions[s.Index] : -1, playerId, RaceRules.Buildings(s)), true, "")).ToList();
    var (ordered, chosen) = Destinations.Order(places, WakePlace.Nearest, true, 7);
    Console.WriteLine($"from The Hub, nearest first: {string.Join(" | ", ordered.Take(6).Select(d => d.Name + " (" + d.Note + ")"))}");
    Check(chosen == 0 && ordered.All(d => d.Distance >= Destinations.TooClose), "nearest: the default is the first place, none within 1 km of the fall");
}
Console.WriteLine(failures == 0 ? "ALL PASS" : $"{failures} FAILED");
return failures == 0 ? 0 : 1;
