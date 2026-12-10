using System.Numerics;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Ragdolls;

namespace LastStand;

/// <summary>The player's answer (made by the box, applied in the next tick). <see cref="Place"/>: the chosen <see cref="Destination.Key"/>.</summary>
public sealed record LastStandAnswer(long Serial, bool Respawn, string? Place) : SimCommand;

/// <summary>The open question, as the box draws it (immutable; replaced, never changed, so the window thread can read it at any time).</summary>
public sealed record Question(long Serial, CharacterId Id, string Name, DeathCause Cause, IReadOnlyList<Destination> Places, int Chosen, long Fee,
    bool Belongings, long? RespawnsLeft, long AskedTick);

/// <summary>
/// Last Stand's tick system: decides who is protected (<see cref="Guard"/>), opens the question, and carries out the answer. A rescue takes a few
/// ticks, because a knocked-out body is a ragdoll that puts the person back where it lies when they get up: they are freed, fed if starving, stopped
/// and healed first; once they stand (stood up if they would rather play dead), they and their animals are moved; a move that did not take is tried
/// again (up to three times). Saves the respawns used.
/// </summary>
public sealed class LastStandSystem : ITickSystem, IModSaveData
{
    internal static volatile LastStandSystem? Current;
    static long serials;

    /// <summary>Hunger a starving person is fed to (half of the full 3: "hungry", well above the point where hunger knocks them out).</summary>
    public const float FedHunger = 1.5f;
    /// <summary>Animals this close (300 m) come along.</summary>
    public const float AnimalRange = 300 * Destinations.UnitsPerMetre;
    /// <summary>Ticks a healed person may stay down before they are moved anyway (3 s).</summary>
    const long StandUpTicks = 90;
    /// <summary>A move counts as taken within this distance of the spot (30 m).</summary>
    const float ArrivedRange = 30 * Destinations.UnitsPerMetre;
    const int MaxMoves = 3;
    /// <summary>The most places offered in the box.</summary>
    const int MaxPlaces = 12;

    readonly PopulationData data;
    readonly RngPurpose purpose;
    readonly CarrySystem? carry;
    readonly PopulationSystem? pop;
    readonly RagdollSystem? ragdolls;
    readonly RaceRules races;
    readonly ModContext? context;
    readonly Guard guard = new();

    // Set in the serial Inputs step, read by the death patch in the parallel body step.
    volatile MedicalState? protectedMedical;
    // Set by the death patch (at most one person is protected, so one writer).
    volatile bool caught;
    volatile int caughtCause;

    volatile Question? question;
    Rescue? rescue;
    long respawns;
    long rescueSerial;

    sealed class Rescue
    {
        public required CharacterId Id;
        public required string Name;
        public required Destination Place;
        public required Vector3 Spot;
        public required DeathCause Cause;
        public required long Fee;
        public required int Dropped;
        public required List<CharacterId> Animals;
        public long Since;
        public int Moves;
        public int Retries;
        public bool Moving;
    }

    public LastStandSystem(PopulationData data, RngPurpose purpose, CarrySystem? carry, PopulationSystem? pop, RagdollSystem? ragdolls, ModContext? context)
    {
        this.data = data;
        this.purpose = purpose;
        this.carry = carry;
        this.pop = pop;
        this.ragdolls = ragdolls;
        this.context = context;
        races = new RaceRules(data);
    }

    /// <summary>The question on screen, or null.</summary>
    internal Question? Question => question;
    /// <summary>Counts finished rescues (the camera follows each).</summary>
    internal long RescueSerial => Interlocked.Read(ref rescueSerial);
    internal CharacterId? LastRescued { get; private set; }
    internal long LastRescueTick { get; private set; }
    internal long Respawns => respawns;

    /// <summary>True when this death is the protected person's: the patch skips it.</summary>
    internal bool Catches(MedicalState medical, DeathCause cause)
    {
        if (!ReferenceEquals(medical, protectedMedical)) return false;
        // Several checks can fire in one tick (a huge blow destroys a vital part and empties the blood): keep the one that tells the story best.
        if (!caught || Rank(cause) > Rank((DeathCause)caughtCause)) caughtCause = (int)cause;
        caught = true;
        return true;
    }

    internal static int Rank(DeathCause cause) => cause switch
    {
        // A blow that destroys a vital part also empties the blood: that is a mortal wound, not bleeding out (which has no vital part destroyed).
        DeathCause.Eaten => 5, DeathCause.Butchered => 4, DeathCause.Starvation => 3, DeathCause.VitalPart => 2, DeathCause.BloodLoss => 1, _ => 0,
    };

    /// <summary>For the F10 test row (window thread, a plain read of the last serial step's choice).</summary>
    internal CharacterId ProtectedForTest => question is null && rescue is null ? guard.Protected : CharacterId.None;
    /// <summary>How many of the player's people were alive at the last tick (the F10 test row refuses with more than one).</summary>
    internal int LivingForTest { get; private set; }
    internal string ProtectedNameForTest => guard.ProtectedName;

    internal bool Protects(MedicalState medical) => ReferenceEquals(medical, protectedMedical);

    /// <summary>Respawns left under the limit (null: no limit).</summary>
    long? Left(Options o) => o.RespawnLimit > 0 ? Math.Max(0, o.RespawnLimit - respawns) : null;

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        // The world that ticks is the current one (a failed load keeps the old world running after a new system was made).
        if (!ReferenceEquals(Current, this)) { Current = this; Host.Reset(); }
        tickWorld = world;
        try { Tick(world, commands); }
        catch (Exception e)
        {
            // A throw here would stop the game's tick: log it and carry on with nobody protected this tick rather than crash.
            LogError($"tick {world.Tick}: {e}");
            protectedMedical = null;
        }
    }

    void Tick(World world, IReadOnlyList<SimCommand> commands)
    {
        var o = Options.Current;
        foreach (var command in commands)
        {
            if (command is LastStandAnswer answer && question is { } q && q.Serial == answer.Serial) Answer(world, q, answer, o);
            else if (command is LastStandTest test) Test(world, test);
        }

        bool attempted = caught;
        caught = false;
        var cause = (DeathCause)caughtCause;

        if (rescue is not null) StepRescue(world, o);

        var living = Living(world);
        LivingForTest = living.Count;
        StepDeclined(world, living);
        switch (guard.Step(world.Tick, living, attempted, o.Enabled && Left(o) is not 0))
        {
            case GuardEvent.Ask:
                guard.Cause = cause;
                Ask(world, o, cause);
                break;
            case GuardEvent.PulledThrough:
                Log($"{question?.Name} stopped dying before an answer; question withdrawn");
                if (question is { } pulled) world.Post(Texts.PulledThrough(pulled.Name));
                question = null;
                break;
            case GuardEvent.QuestionGone:
                Log($"{question?.Name} is gone; question withdrawn");
                question = null;
                break;
            case GuardEvent.Released:
                Log("the protected person tried to die while someone else lives: that death goes through, protection moves on");
                break;
        }
        protectedMedical = Medical(world, guard.Protected);
        Warm(world);
    }

    (CharacterId Id, string Name, long Since)? declined;

    /// <summary>
    /// After "Let them die": the death the game tries again happens within a tick or two. If the cause has passed in the meantime (stun wears off,
    /// blood comes back: possible when the game was not paused), the choice still stands: a mortal blow as the F10 test gives. The message is
    /// posted when they are dead.
    /// </summary>
    void StepDeclined(World world, List<Survivor> living)
    {
        if (declined is not { } d) return;
        if (!living.Any(x => x.Id == d.Id))
        {
            declined = null;
            if (world.Characters.TryResolveNext(d.Id, out int slot) && world.Characters.Cold(slot)?.Medical is { Dead: true }) world.Post(Texts.Died(d.Name));
            return;
        }
        if (world.Tick - d.Since == 10 && Medical(world, d.Id) is { } m && m.Parts.FirstOrDefault(p => p.IsVital) is { } part)
        {
            Log($"{d.Name} stopped dying after the answer; the choice stands");
            Enqueue(new DebugDamage([d.Id], 100000, part.Template.StringId) { Tick = world.Tick + 1 });
        }
        if (world.Tick - d.Since > 60) declined = null;
    }

    string? warmedRace;

    /// <summary>
    /// When someone new is protected, a worker works out bars and race rules for their race over every town, so the question opens without a
    /// hitch (measured 0.6-0.8 s on a 730-mod world when cold). Reads only boot data (towns, buildings, dialogue); a town a world state changed
    /// since is worked out again when asked.
    /// </summary>
    void Warm(World world)
    {
        if (guard.Protected == CharacterId.None || !world.Characters.TryResolveNext(guard.Protected, out int slot) || world.Characters.Cold(slot)?.Race is not { } race) return;
        if (race.StringId == warmedRace) return;
        warmedRace = race.StringId;
        int player = world.Player.Faction;
        string? playerId = player >= 0 && player < data.Factions.Count ? data.Factions[player].Id : null;
        var towns = data.Sites.Where(x => x.Town.Type is Meitou.Data.Gameplay.TownType.Town or Meitou.Data.Gameplay.TownType.Village)
            .Select(x => (Site: x, Town: x.Town, Faction: x.Index < data.SiteFactions.Count ? data.SiteFactions[x.Index] : -1, Buildings: RaceRules.Buildings(x))).ToList();
        string id = race.StringId, name = race.Name;
        Task.Run(() =>
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                foreach (var (site, town, faction, buildings) in towns)
                {
                    races.HasBar(site, town, faction, playerId, buildings);
                    if (faction != player && Destinations.Welcoming(data, faction, player)) races.Unwelcome(site, town, faction, id, playerId, buildings);
                }
                Log($"towns worked out for a {name} in {clock.ElapsedMilliseconds} ms ({towns.Count} towns)");
            }
            catch (Exception e) { LogError($"working out the towns failed (they are worked out when asked instead): {e.Message}"); }
        });
    }

    /// <summary>The F10 test: a mortal blow on a vital part, through the game's own damage cheat, if the target is still the one protected.</summary>
    void Test(World world, LastStandTest test)
    {
        if (test.Target != guard.Protected || question is not null || rescue is not null || Medical(world, test.Target) is not { } medical)
        {
            Log("test: the target is no longer the person protected; nothing done");
            return;
        }
        // With anyone else alive the protected person's death is let through (that is the rule), so the test would kill them.
        if (Living(world).Count != 1)
        {
            Log("test: more than one of your people is alive; nothing done (it would be a real death)");
            return;
        }
        var part = medical.Parts.FirstOrDefault(p => p.IsVital);
        if (part is null) { Log("test: no vital part found"); return; }
        Enqueue(new DebugDamage([test.Target], 100000, part.Template.StringId) { Tick = world.Tick + 1 });
        Log($"test: a mortal blow to {guard.ProtectedName}'s {part.Template.StringId}");
    }

    /// <summary>The player's living people (animals excluded), in slot order.</summary>
    static List<Survivor> Living(World world)
    {
        var table = world.Characters;
        var list = new List<Survivor>();
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (!table.Next[slot].Alive || table.Cold(slot) is not { IsPlayer: true } cold || cold.Medical is not { Dead: false }) continue;
            if (IsAnimal(cold)) continue;
            list.Add(new Survivor(table.IdOf(slot), cold.Name));
        }
        return list;
    }

    static bool IsAnimal(CharacterCold cold) => cold.Fighter?.IsAnimal == true || cold.Animal is not null;

    static MedicalState? Medical(World world, CharacterId id) =>
        id != CharacterId.None && world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot) is { Medical: { Dead: false } m } ? m : null;

    void Ask(World world, Options o, DeathCause cause)
    {
        var id = guard.Asking;
        if (!world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot) is not { } cold) return;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        List<Destination> safe;
        try { safe = Destinations.Safe(world, data, pop, races, cold, world.Characters.Next[slot].Position); }
        catch (Exception e)
        {
            LogError($"could not list the safe towns: {e.Message}");
            safe = [];
        }
        ulong roll = Rng.Hash(world.Seed, Rng.Key(id), purpose, (ulong)respawns);
        var (places, chosen) = Destinations.Order(safe, o.WakeUpIn, o.KnownTownsOnly, roll);
        if (places.Count > MaxPlaces)
        {
            var keep = places[chosen];
            places = [.. places.Take(MaxPlaces)];
            if (!places.Contains(keep)) places[^1] = keep;
            chosen = places.IndexOf(keep);
        }
        long fee = o.MedicFee > 0 ? world.Player.Money * o.MedicFee / 100 : 0;
        var q = new Question(Interlocked.Increment(ref serials), id, cold.Name, cause, places, chosen, fee, o.LeaveBelongings, Left(o), world.Tick);
        Log($"{cold.Name} would have died ({cause}); {places.Count} safe place(s) of {safe.Count} in {clock.ElapsedMilliseconds} ms, "
            + $"default {(chosen >= 0 ? places[chosen].Name : "none")}; {(o.AutoRespawn ? "respawning without asking" : "asking")}");
        if (o.AutoRespawn) Answer(world, q, new LastStandAnswer(q.Serial, true, chosen >= 0 ? places[chosen].Key : null) { Tick = world.Tick }, o);
        else question = q;
    }

    void Answer(World world, Question q, LastStandAnswer a, Options o)
    {
        question = null;
        if (!a.Respawn)
        {
            guard.Declined(world.Tick);
            declined = (q.Id, q.Name, world.Tick);
            Log($"{q.Name}: let them die");
            return;
        }
        var table = world.Characters;
        if (!table.TryResolveNext(q.Id, out int slot) || table.Cold(slot) is not { Medical: { Dead: false } medical } cold)
        {
            Log($"{q.Name} is gone before the rescue");
            guard.Reset();
            return;
        }
        var place = q.Places.FirstOrDefault(p => p.Key == a.Place) ?? (q.Chosen >= 0 ? q.Places[q.Chosen] : null);
        guard.Rescued(world.Tick);
        respawns++;
        // Fed: a starving person would die of it again as soon as the heal landed (the heal does not touch hunger).
        if (medical.Hunger < FedHunger) medical.Hunger = FedHunger;
        bool free = Free(world, q.Id, q.Name, cold);
        var heal = new DebugHeal([q.Id], Limbs: o.HealLimbs) { Tick = world.Tick + 1 };
        var stop = new StopCommand([q.Id]) { Tick = world.Tick + 1 };
        if (place is null || !free)
        {
            Enqueue(stop);
            Enqueue(heal);
            world.Post(place is null ? Texts.NoTown(q.Name) : Texts.HealedInPlace(q.Name));
            Log($"{q.Name} healed in place ({(place is null ? "no safe town" : "still held")})");
            return;
        }
        long fee = o.MedicFee > 0 ? Math.Min(world.Player.Money, world.Player.Money * o.MedicFee / 100) : 0;
        if (fee > 0) Enqueue(new DebugMoney(-fee) { Tick = world.Tick + 1 });
        int dropped = o.LeaveBelongings ? DropBelongings(world, slot, cold) : 0;
        var animals = o.BringAnimals ? AnimalsNear(world, slot) : [];
        Enqueue(stop);
        Enqueue(heal);
        var spot = Destinations.Spot(world, place, world.Seed, Rng.Key(q.Id), purpose);
        rescue = new Rescue
        {
            Id = q.Id, Name = q.Name, Place = place, Spot = spot, Cause = q.Cause, Fee = fee, Dropped = dropped, Animals = animals, Since = world.Tick,
        };
        Log($"rescuing {q.Name} to {place.Name} ({spot.X:0}, {spot.Z:0}): fee {fee}, {dropped} item(s) left behind, {animals.Count} animal(s)");
    }

    /// <summary>One tick of a rescue under way (serial).</summary>
    void StepRescue(World world, Options o)
    {
        var r = rescue!;
        var table = world.Characters;
        if (!table.TryResolveNext(r.Id, out int slot) || table.Cold(slot) is not { Medical: { Dead: false } medical } cold)
        {
            Log($"{r.Name} is gone during the rescue");
            rescue = null;
            return;
        }
        guard.HoldQuiet(world.Tick + 30);
        if (!r.Moving)
        {
            // Healed (the heal lands the tick after the answer): one who would rather play dead is stood up, as the player's get-up order does.
            if (world.Tick > r.Since + 1 && medical.PlayingDead) medical.StandUp();
            // Up, out of the whole-body ragdoll, and its get-up blend over (moved during the blend, the body is drawn stretched back).
            bool up = !medical.Incapacitated && ragdolls?.WasWhole(r.Id) != true && ragdolls?.Publish(r.Id) is null;
            if (up) { Move(world, r); return; }
            if (world.Tick - r.Since <= StandUpTicks) return;
            // Still down (knocked out again?): never move a ragdoll (getting up would put them back). Heal and stand them up again, a few times.
            if (++r.Retries <= MaxMoves)
            {
                Log($"{r.Name} is still down after {StandUpTicks} ticks; healing again ({r.Retries})");
                Enqueue(new StopCommand([r.Id]) { Tick = world.Tick + 1 });
                Enqueue(new DebugHeal([r.Id], Limbs: o.HealLimbs) { Tick = world.Tick + 1 });
                r.Since = world.Tick;
                return;
            }
            rescue = null;
            LogError($"{r.Name} would not get up; left where they lie");
            world.Post(Texts.HealedInPlace(r.Name));
            return;
        }
        if (world.Tick - r.Since < 3) return;
        var at = table.Next[slot].Position;
        float off = Vector2.Distance(new Vector2(at.X, at.Z), new Vector2(r.Spot.X, r.Spot.Z));
        if (off > ArrivedRange && r.Moves < MaxMoves)
        {
            Log($"{r.Name} is {off:0} units from the spot after move {r.Moves}; moving again");
            Move(world, r);
            return;
        }
        rescue = null;
        if (off > ArrivedRange)
        {
            LogError($"{r.Name} did not stay at {r.Place.Name} after {r.Moves} moves ({off:0} units off)");
            world.Post(Texts.HealedInPlace(r.Name));
            return;
        }
        // A character on Hold keeps the spot they got up on as their hold point: move it with them.
        if (cold.HoldPoint is not null) cold.HoldPoint = table.Next[slot].Position;
        Enqueue(new SelectCommand([r.Id]) { Tick = world.Tick + 1 });
        LastRescued = r.Id;
        LastRescueTick = world.Tick;
        Interlocked.Increment(ref rescueSerial);
        int animals = r.Animals.Count(a => table.TryResolveNext(a, out _));
        int variant = (int)(Rng.Hash(world.Seed, Rng.Key(r.Id), purpose, 9000 + (ulong)respawns) % 4);
        world.Post(Texts.WokeUp(r.Name, r.Place.Name, r.Cause, r.Fee, r.Dropped, animals, Left(o), variant));
        Log($"{r.Name} woke up in {r.Place.Name}");
    }

    void Move(World world, Rescue r)
    {
        var movers = new List<CharacterId> { r.Id };
        movers.AddRange(r.Animals.Where(a => world.Characters.TryResolveNext(a, out _)));
        Enqueue(new StopCommand(movers) { Tick = world.Tick + 1 });
        Enqueue(new DebugTeleport(movers, r.Spot) { Tick = world.Tick + 1 });
        r.Moving = true;
        r.Moves++;
        r.Since = world.Tick;
    }

    /// <summary>
    /// Out of a carrier's arms, out of a cage or a bed, through the game's own release, before anything moves. False when they are still held
    /// (a release that did not take): then they are healed where they lie rather than moved while the game thinks someone holds them.
    /// </summary>
    bool Free(World world, CharacterId id, string name, CharacterCold c)
    {
        var table = world.Characters;
        try
        {
            if (!c.CarriedBy.IsNone && table.TryResolveNext(c.CarriedBy, out int carrier))
            {
                carry?.LetGo(world, carrier);
                Log($"{name} was being carried: let go");
            }
            if (c.InSomething != Meitou.Simulation.Locks.HeldState.None)
            {
                bool caged = c.IsImprisoned;
                world.Fixtures.ReleaseHeld(world, id);
                Log($"{name} was {(caged ? "caged" : "held")}: released");
            }
        }
        catch (Exception e) { LogError($"could not free {name}: {e.Message}"); }
        return c.CarriedBy.IsNone && c.InSomething == Meitou.Simulation.Locks.HeldState.None;
    }

    /// <summary>What they carry (not what they wear) onto the ground around them, as the game drops a burst character's gear. The count dropped.</summary>
    int DropBelongings(World world, int slot, CharacterCold cold)
    {
        if (cold.Inventory is not { } inventory) return 0;
        var id = world.Characters.IdOf(slot);
        var at = world.Characters.Next[slot].Position;
        var carried = inventory.Items.Where(i => i.Section is "main" or "backpack_content").ToList();
        ulong n = 0;
        foreach (var item in carried)
        {
            float angle = Rng.Float(Rng.Hash(world.Seed, Rng.Key(id), purpose, 5000 + n++)) * MathF.Tau;
            float far = MathF.Sqrt(Rng.Float(Rng.Hash(world.Seed, Rng.Key(id), purpose, 5000 + n++))) * 20;
            float yaw = Rng.Float(Rng.Hash(world.Seed, Rng.Key(id), purpose, 5000 + n++)) * MathF.Tau;
            inventory.Items.Remove(item);
            item.Section = "main";
            var spot = at + new Vector3(MathF.Sin(angle), 0, MathF.Cos(angle)) * far;
            spot.Y = world.Walkability.GroundHeight(spot.X, spot.Z, at.Y);
            world.GroundItems.Drop(item, spot, yaw);
        }
        return carried.Count;
    }

    /// <summary>The player's animals within <see cref="AnimalRange"/>, standing and not held by anyone.</summary>
    static List<CharacterId> AnimalsNear(World world, int slot)
    {
        var table = world.Characters;
        var at = table.Next[slot].Position;
        var list = new List<CharacterId>();
        for (int s = 0; s < table.HighWater; s++)
        {
            if (s == slot || !table.Next[s].Alive || table.Cold(s) is not { IsPlayer: true } c || !IsAnimal(c)) continue;
            if (c.Medical is not { Incapacitated: false } || !c.CarriedBy.IsNone || c.InSomething != Meitou.Simulation.Locks.HeldState.None) continue;
            var p = table.Next[s].Position;
            if (Vector2.DistanceSquared(new Vector2(p.X, p.Z), new Vector2(at.X, at.Z)) <= AnimalRange * AnimalRange) list.Add(table.IdOf(s));
        }
        return list;
    }

    World? tickWorld;

    /// <summary>A command decided inside the tick: the world's deferred queue (its order against the host's commands is then fixed).</summary>
    void Enqueue(SimCommand command)
    {
        if (tickWorld is { } w) w.Defer(command);
        else context?.Enqueue(command);
    }
    void Log(string message) => context?.Log(message);
    void LogError(string message) => context?.LogError(message);

    // ------------------------------------------------------------------ save data

    /// <summary>Version 2: the respawns used. Version 1 (Last Stand v2) wrote the same number.</summary>
    public void Write(Stream stream)
    {
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(2);
        w.Write(respawns);
    }

    public void Read(Stream stream)
    {
        using var r = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        int version = r.ReadInt32();
        if (version is 1 or 2) respawns = r.ReadInt64();
        else LogError($"save data version {version} is newer than this Last Stand: respawns used start at 0");
    }

    /// <summary>The F10 row.</summary>
    internal string Status(long tick)
    {
        var o = Options.Current;
        string limit = Left(o) is { } left ? $", {left} of {o.RespawnLimit} respawn(s) left" : $", {respawns} respawn(s) used";
        if (!o.Enabled && question is null) return $"Last stand: off{limit}";
        if (Left(o) is 0 && question is null) return $"Last stand: no respawns left ({respawns} used)";
        if (rescue is { } r) return $"Last stand: rescuing {r.Name} to {r.Place.Name}{limit}";
        return $"Last stand: {guard.Describe(tick)}{limit}";
    }
}
