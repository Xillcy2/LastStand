using System.Collections.Concurrent;
using System.Numerics;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Dialogue;
using Meitou.Data.World;
using Meitou.Simulation;

namespace LastStand;

public enum PlaceKind { Town, Village, Outpost }

/// <summary>A place a rescued person can wake up in. <see cref="Key"/> names it in the answer ("town:12", "outpost:2").</summary>
public sealed record Destination(string Key, string Name, Vector3 Position, float Distance, PlaceKind Kind, bool HasBar, bool Known, string Faction)
{
    /// <summary>The box's line under the town's name: what it is, how far, who holds it.</summary>
    public string Note => string.Join(", ", new[]
    {
        Kind switch { PlaceKind.Outpost => "your outpost", PlaceKind.Village => HasBar ? "village with a bar" : "village", _ => HasBar ? "town with a bar" : "town" },
        Texts.Distance(Distance),
        Kind == PlaceKind.Outpost ? "" : Faction,
    }.Where(s => s.Length > 0));
}

/// <summary>
/// Which places are safe to wake up in, and in what order they are offered. The rules are the game's own where it has one: the new game's
/// fallback start towns (a town or village held by a real faction that is not bandits and not hostile to you, <c>PopulationSystem.StartPlace</c>);
/// and on top of it what would greet a rescued person badly: a town wiped out, a town a world state has turned (ruins, another faction) that has
/// not loaded since, a faction the person has a bounty with, and residents whose dialogue attacks the person's race on sight.
/// </summary>
public static class Destinations
{
    /// <summary>World units per metre.</summary>
    public const float UnitsPerMetre = 10;
    /// <summary>A place without a bar counts as this much farther when choosing the nearest (a bar, a bed, people: a better place to come to).</summary>
    public const float NoBarPenalty = 1.5f;
    /// <summary>Places closer than this to where they fell (1 km) are left out while there is a farther one: whoever downed them is still there.</summary>
    public const float TooClose = 1000 * UnitsPerMetre;

    /// <summary>
    /// The places in the order the box offers them, and the one chosen by default (index into the list). Pure, for the tests.
    /// Known places only while there is one (when <paramref name="knownFirst"/>); outposts always count as known. Places within
    /// <see cref="TooClose"/> of the fall only when there is nothing farther.
    /// </summary>
    public static (List<Destination> Places, int Chosen) Order(IEnumerable<Destination> safe, WakePlace mode, bool knownFirst, ulong roll)
    {
        var all = safe.ToList();
        if (all.Any(d => d.Distance >= TooClose)) all = [.. all.Where(d => d.Distance >= TooClose)];
        if (knownFirst && all.Any(d => d.Known)) all = [.. all.Where(d => d.Known)];
        var ordered = all
            .OrderBy(d => d.Kind == PlaceKind.Outpost && mode == WakePlace.Outpost ? 0 : 1)
            .ThenBy(d => d.Distance * (d.HasBar || d.Kind == PlaceKind.Outpost ? 1 : NoBarPenalty))
            .ThenBy(d => d.Key, StringComparer.Ordinal)
            .ToList();
        if (ordered.Count == 0) return (ordered, -1);
        if (mode != WakePlace.Random) return (ordered, 0);
        // Random: any town, not an outpost (that is a choice of its own).
        var towns = Enumerable.Range(0, ordered.Count).Where(i => ordered[i].Kind != PlaceKind.Outpost).ToList();
        if (towns.Count == 0) return (ordered, 0);
        return (ordered, towns[(int)(roll % (ulong)towns.Count)]);
    }

    /// <summary>Every safe place for <paramref name="who"/>, measured from <paramref name="from"/>. Serial tick step only.</summary>
    public static List<Destination> Safe(World world, PopulationData data, PopulationSystem? pop, RaceRules races, CharacterCold who, Vector3 from)
    {
        var result = new List<Destination>();
        int player = world.Player.Faction;
        string? playerId = player >= 0 && player < data.Factions.Count ? data.Factions[player].Id : null;
        var known = world.Player.Towns;
        foreach (var site in data.Sites)
        {
            if (TownNow(data, pop, site, player, out int faction) is not { } town) continue;
            if (town.Type is not (TownType.Town or TownType.Village)) continue;
            if (!Welcoming(data, faction, player)) continue;
            if (pop?.PoolsOf(site.Index) is { Ded: true }) continue;                                     // wiped out
            if (who.Bounties is { } b && faction != player && b.BookedAmount(data.Relations, faction) > 0) continue;
            var buildings = RaceRules.Buildings(site);
            if (faction != player && who.Race is { } race && races.Unwelcome(site, town, faction, race.StringId, playerId, buildings)) continue;
            bool bar = races.HasBar(site, town, faction, playerId, buildings);
            bool isKnown = site.Index < known.Length && (known[site.Index] & TownKnowledge.Discovered) != 0;
            string holder = faction >= 0 && faction < data.Factions.Count ? data.Factions[faction].Name : "";
            result.Add(new Destination($"town:{site.Index}", site.Town.Name, site.Position, Flat(from, site.Position),
                town.Type == TownType.Village ? PlaceKind.Village : PlaceKind.Town, bar, isKnown, holder));
        }
        // The player's own outposts that still stand (a finished building of theirs in it).
        foreach (var outpost in world.Buildings.Towns)
        {
            if (outpost.Owner != player) continue;
            if (!world.Buildings.All.Any(s => s.Town == outpost.Number && s.Owner == player && s.Complete && !s.Destroyed)) continue;
            result.Add(new Destination($"outpost:{outpost.Number}", outpost.Name, outpost.Position, Flat(from, outpost.Position), PlaceKind.Outpost, false, true, ""));
        }
        return result;
    }

    /// <summary>
    /// What the town is now: a loaded town as it stands; an unloaded one as it will be when it loads (<c>PopulationSystem.Replace</c>'s choice:
    /// of its <c>override town</c> list, the heaviest entry whose world states all hold, not the replacement already in place). Null: not a town.
    /// </summary>
    internal static TownData? TownNow(PopulationData data, PopulationSystem? pop, TownSite site, int player, out int faction)
    {
        faction = site.Index < data.SiteFactions.Count ? data.SiteFactions[site.Index] : -1;
        var town = site.Town;
        // Loaded or loading: Replace has run for it already. The player's own towns are never replaced (the game's test uses the world's player faction).
        if (pop is null || pop.StatusOf(site.Index) != SiteStatus.Unloaded || faction >= 0 && faction == (player >= 0 ? player : data.PlayerFaction)
            || town.OverrideTown.Count == 0) return town;
        TownData? best = null;
        int weight = 0;
        foreach (var link in town.OverrideTown)
        {
            if (data.Db.Find(link.Id) is not { Type: Rec.Town } record || record.StringId == site.Replacement?.Id) continue;
            var candidate = TownData.From(record);
            var states = candidate.WorldState.Where(w => data.Db.Find(w.Id) is { Type: Rec.WorldEventState }).DistinctBy(w => w.Id).ToList();
            if (states.Count > weight && states.All(w => IWorldStates.Passes(pop.States, data.Db, w.Id, w.V0))) (best, weight) = (candidate, states.Count);
        }
        if (best is null) return town;
        // A replacement that names no faction keeps the town's (as SetReplacement does).
        if (best.Faction is { } id) faction = data.FactionIndex(id);
        return best;
    }

    /// <summary>The new game's fallback start test: a real faction, not bandits, not hostile to the player (the player's own towns always).</summary>
    internal static bool Welcoming(PopulationData data, int faction, int player)
    {
        if (faction < 0 || faction >= data.Factions.Count) return false;
        if (faction == player) return true;
        var f = data.Factions[faction];
        if (f.NotReal || f.FundamentalType == FundamentalType.Bandit) return false;
        return player >= 0 && data.Relations.Get(faction, player) > FactionRelations.HostileThreshold;
    }

    static bool SafeIsDestroyed(World world, TownBuilding b)
    {
        try { return world.Fixtures.IsDestroyed(b); }
        catch { return false; }
    }

    static float Flat(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.X, a.Z), new Vector2(b.X, b.Z));

    /// <summary>
    /// Where in the place to put them: the centre when the ground there is walkable, else the first walkable point of up to 20 tries in growing
    /// circles (the new game's own start rule, <c>PopulationSystem.StartPlayer</c>).
    /// </summary>
    public static Vector3 Spot(World world, Destination d, ulong seed, ulong key, RngPurpose purpose)
    {
        var centre = new Vector2(d.Position.X, d.Position.Z);
        var at = centre;
        if (!world.Walkability.IsWalkable(centre.X, centre.Y))
            for (int attempt = 0; attempt < 20; attempt++)
            {
                var p = Rng.PointInDisc(Rng.Hash(seed, key, purpose, (ulong)(1000 + attempt)), centre, 50 * (1 + attempt));
                if (world.Walkability.IsWalkable(p.X, p.Y)) { at = p; break; }
            }
        return new Vector3(at.X, d.Position.Y, at.Y);
    }
}

/// <summary>
/// Towns whose own people attack someone of a race on sight. Kenshi keeps that in dialogue, not in faction data: a resident's "I see a neutral
/// squad" lines (event 3) limited to target races, with an attack, temporary-enemy or "surrender, non-humans" effect on the line or a reply
/// below it. Two rules keep it to race hostility (measured on the 730-mod world, LastStandCheck towns):
/// <list type="bullet">
/// <item>only the town faction's own residents count (a hired mercenary's or a visitor's lines are not the town's rule);</item>
/// <item>a line that would hit the faction's own member races too is about something else (contraband, a bounty, a quest), not race.</item>
/// </list>
/// Conditions on the lines are not judged, so what is left leans to "unwelcome": a town wrongly left out costs a farther town, a town wrongly
/// offered costs a fight on arrival. Cached per town and race; also answers whether a town has a bar (its residents' designation 3).
/// </summary>
public sealed class RaceRules(PopulationData data)
{
    /// <summary>"I see a neutral squad" (docs/game/dialogue.md).</summary>
    public const int SeeNeutral = 3;
    const int DesignationBar = 3;
    static readonly int[] Hostile = [DialogueActions.AttackChaseForever, DialogueActions.FlagTempEnemy, DialogueActions.SurrenderNonHumans, DialogueActions.AttackStayNearHome];

    // Keyed by placement, the record the town is made from now (a replaced town keeps its placement's id, so the replacement's own id is used)
    // and its faction: one TOWN record can be placed at several sites, and a world state can turn a town into another.
    readonly ConcurrentDictionary<(int Site, string Made, int Faction, string Race), bool> cache = new();
    readonly ConcurrentDictionary<(int Site, string Made, int Faction), (List<SquadTemplate> Own, bool Bar)> towns = new();

    /// <summary>The record a site's town is made from: a predicted replacement's own id, else the replacement in place, else the town.</summary>
    static string Made(TownSite site, TownData town) => !ReferenceEquals(town, site.Town) ? town.Id : site.Replacement?.Id ?? town.Id;

    /// <summary>
    /// The town's buildings, copied: read on the tick thread (the list is changed in place there) and handed to the worker as a copy.
    /// </summary>
    public static IReadOnlyList<TownBuilding> Buildings(TownSite site) => [.. site.Buildings];

    public bool Unwelcome(TownSite site, TownData town, int faction, string race, string? playerFactionId, IReadOnlyList<TownBuilding> buildings)
    {
        var key = (site.Index, Made(site, town), faction, race);
        if (cache.TryGetValue(key, out bool known)) return known;
        try { return cache.GetOrAdd(key, _ => Compute(town, faction, race, playerFactionId, Residents(site, town, faction, playerFactionId, buildings).Own)); }
        catch (Exception e)
        {
            // Not cached: asked again next time.
            LastStandMod.Context?.LogError($"race check for {town.Name} failed, treating it as safe this once: {e.Message}");
            return false;
        }
    }

    /// <summary>A bar among the town's buildings: a bar building, or residents housed with the bar designation (as the game houses them).</summary>
    public bool HasBar(TownSite site, TownData town, int faction, string? playerFactionId, IReadOnlyList<TownBuilding> buildings)
    {
        if (buildings.Any(b => b.IsBar)) return true;
        try { return Residents(site, town, faction, playerFactionId, buildings).Bar; }
        catch { return false; }
    }

    (List<SquadTemplate> Own, bool Bar) Residents(TownSite site, TownData town, int faction, string? playerFactionId, IReadOnlyList<TownBuilding> buildings) =>
        towns.GetOrAdd((site.Index, Made(site, town), faction), _ =>
        {
            var db = data.Db;
            var factionData = faction >= 0 && faction < data.Factions.Count ? data.Factions[faction] : null;
            var housed = ResidentHomes.Assign(db, town, factionData, buildings, playerFactionId);
            var all = housed.Select(h => h.Template).ToList();
            foreach (var link in town.RoamingSquads.Concat(town.BarSquads).Concat(town.Residents))
                if (db.Find(link.Id) is { Type: Rec.SquadTemplate } r) all.Add(SquadTemplate.From(r));
            string? own = factionData?.Id;
            var mine = all.Where(t => t.Faction is null || t.Faction == own).DistinctBy(t => t.Id).ToList();
            return (mine, housed.Any(h => h.Template.BuildingDesignation == DesignationBar));
        });

    bool Compute(TownData town, int faction, string race, string? playerFactionId, List<SquadTemplate> own)
    {
        var factionData = faction >= 0 && faction < data.Factions.Count ? data.Factions[faction] : null;
        var ownRaces = factionData?.Races.Select(r => r.Id).ToList() ?? [];
        var dialogue = data.Dialogue;
        foreach (var t in own)
        {
            var members = new List<(string Id, bool Leader)>();
            if (t.Leader is { } leader) members.Add((leader.Id, true));
            members.AddRange(t.Squad.Concat(t.Squad2).Select(m => (m.Id, false)));
            foreach (var (id, isLeader) in members.Distinct())
                foreach (var root in dialogue.SetFor(id, t.Id, isLeader, false, false).For(SeeNeutral))
                    if (Attacks(dialogue, root, race, ownRaces, raceLimited: false, ownToo: true, depth: 0)) return true;
        }
        return false;
    }

    /// <summary>
    /// A hostile line reached through lines limited to target races that all include <paramref name="race"/> and not all include one of the
    /// faction's own races.
    /// </summary>
    internal static bool Attacks(DialogueDatabase dialogue, DialogueNode node, string race, IReadOnlyList<string> ownRaces, bool raceLimited, bool ownToo, int depth)
    {
        if (depth > 12) return false;
        if (node.TargetRace.Count > 0)
        {
            if (!dialogue.RaceMatches(race, node.TargetRace)) return false;   // this branch is for other races
            raceLimited = true;
            ownToo = ownToo && ownRaces.Any(own => dialogue.RaceMatches(own, node.TargetRace));
        }
        if (raceLimited && !ownToo && node.Effects.Any(e => Hostile.Contains(e.Action))) return true;
        foreach (var child in node.Children)
            if (Attacks(dialogue, child, race, ownRaces, raceLimited, ownToo, depth + 1)) return true;
        return false;
    }
}
