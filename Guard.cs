using Meitou.Simulation;
using Meitou.Simulation.Bodies;

namespace LastStand;

/// <summary>One living person of the player's, as the guard sees them in a tick's serial step (slot order).</summary>
public readonly record struct Survivor(CharacterId Id, string Name);

/// <summary>What a <see cref="Guard.Step"/> decided that the system acts on.</summary>
public enum GuardEvent
{
    None,
    /// <summary>The protected person tried to die and nobody else of yours is alive: ask (or rescue at once).</summary>
    Ask,
    /// <summary>The person asked about stopped dying (someone patched them up) before an answer: the question is withdrawn.</summary>
    PulledThrough,
    /// <summary>The person asked about is gone (removed from the world, or died some way the patch does not see).</summary>
    QuestionGone,
    /// <summary>The protected person tried to die while someone else of yours lives: that death goes through on the next tick.</summary>
    Released,
}

/// <summary>
/// Who the death patch protects, decided once a tick in the serial step. Pure (no world), so every rule is unit-tested.
///
/// One person is always protected while protection is allowed, not only when one is left: when the last two die in the same tick (two
/// people bleeding out together, a squad starving on the same tick) the protected one is caught and the other dies, so somebody is
/// always left to ask about. When the protected person tries to die while someone else lives, their death is let through on the next
/// tick (the game tries again every tick while the cause lasts) and protection moves to someone else. Which person is protected is
/// chosen here, in the serial step, so the outcome never depends on thread order.
/// </summary>
public sealed class Guard
{
    /// <summary>Ticks with no death attempt from the person asked about before the question is withdrawn (5 s at 30 ticks a second).</summary>
    public const long RecoverTicks = 150;
    /// <summary>Ticks a released or declined death has to happen; a person still alive after that (someone saved them) can be protected again.</summary>
    public const long LetThroughTicks = 150;
    /// <summary>Ticks after a rescue during which death attempts are ignored while the heal lands (3 s).</summary>
    public const long QuietTicks = 90;

    /// <summary>The person whose deaths the patch skips; none when protection is off.</summary>
    public CharacterId Protected { get; private set; } = CharacterId.None;
    public string ProtectedName { get; private set; } = "";
    /// <summary>The person the question is about; none when no question is open.</summary>
    public CharacterId Asking { get; private set; } = CharacterId.None;
    public string AskingName { get; private set; } = "";
    /// <summary>The tick the question was opened.</summary>
    public long AskedAt { get; private set; } = -1;

    long lastAttempt = -1;
    long quietUntil = -1;
    readonly Dictionary<CharacterId, long> released = [];   // let through because someone else lived; may still be protected when nobody else is
    readonly Dictionary<CharacterId, long> declined = [];   // "Let them die": never protected again until the window passes

    /// <summary>True while a rescue's heal is landing.</summary>
    public bool Quiet(long tick) => tick <= quietUntil;

    /// <summary>
    /// One tick's serial step. <paramref name="living"/>: the player's living people (animals excluded), in slot order.
    /// <paramref name="attempted"/>: the person protected since the last step tried to die. <paramref name="allowed"/>: protection is on
    /// and respawns are left (an open question still keeps its person protected until it is answered).
    /// </summary>
    public GuardEvent Step(long tick, IReadOnlyList<Survivor> living, bool attempted, bool allowed)
    {
        Expire(tick, living);
        if (Asking != CharacterId.None)
        {
            if (!IsAlive(living, Asking))
            {
                ClearQuestion();
                Pick(tick, living, allowed);
                return GuardEvent.QuestionGone;
            }
            if (attempted) lastAttempt = tick;
            else if (tick - lastAttempt > RecoverTicks)
            {
                ClearQuestion();
                Pick(tick, living, allowed);
                return GuardEvent.PulledThrough;
            }
            Set(Asking, AskingName);
            return GuardEvent.None;
        }

        var result = GuardEvent.None;
        if (attempted && Protected != CharacterId.None && IsAlive(living, Protected) && !Quiet(tick))
        {
            if (!living.Any(s => s.Id != Protected))
            {
                Asking = Protected;
                AskingName = ProtectedName;
                AskedAt = tick;
                lastAttempt = tick;
                return GuardEvent.Ask;
            }
            released[Protected] = tick + LetThroughTicks;
            result = GuardEvent.Released;
        }
        Pick(tick, living, allowed);
        return result;
    }

    /// <summary>The player answered Respawn and the rescue was sent: keep this person protected while the heal lands, ask nothing meanwhile.</summary>
    public void Rescued(long tick)
    {
        quietUntil = tick + QuietTicks;
        if (Asking != CharacterId.None) Set(Asking, AskingName);
        ClearQuestion();
    }

    /// <summary>A rescue still under way (healing, standing up, moving): keep the rescued person protected and ask nothing until <paramref name="until"/>.</summary>
    public void HoldQuiet(long until)
    {
        if (until > quietUntil) quietUntil = until;
    }

    /// <summary>The player answered Let them die: the death goes through on the next tick.</summary>
    public void Declined(long tick)
    {
        if (Asking == CharacterId.None) return;
        declined[Asking] = tick + LetThroughTicks;
        released.Remove(Asking);
        if (Protected == Asking) Set(CharacterId.None, "");
        ClearQuestion();
    }

    /// <summary>Forget everything (a new world).</summary>
    public void Reset()
    {
        Set(CharacterId.None, "");
        ClearQuestion();
        lastAttempt = quietUntil = -1;
        released.Clear();
        declined.Clear();
    }

    void Pick(long tick, IReadOnlyList<Survivor> living, bool allowed)
    {
        if (Quiet(tick) && IsAlive(living, Protected)) return;   // the rescued person stays protected while the heal lands
        if (!allowed) { Set(CharacterId.None, ""); return; }
        // Keep the current one when it may still be protected (stable choice: no churn while the squad lives).
        if (Protected != CharacterId.None && IsAlive(living, Protected) && !released.ContainsKey(Protected) && !declined.ContainsKey(Protected)) return;
        foreach (var s in living)
            if (!released.ContainsKey(s.Id) && !declined.ContainsKey(s.Id)) { Set(s.Id, s.Name); return; }
        // Only people whose deaths were let through are left: protect one of them anyway rather than nobody (two released people could
        // otherwise die together). The one whose release is oldest goes first; declined people never come back this way.
        foreach (var s in living.Where(s => released.ContainsKey(s.Id)).OrderBy(s => released[s.Id]))
        {
            released.Remove(s.Id);
            Set(s.Id, s.Name);
            return;
        }
        Set(CharacterId.None, "");
    }

    void Expire(long tick, IReadOnlyList<Survivor> living)
    {
        foreach (var map in new[] { released, declined })
            foreach (var id in map.Keys.ToList())
                if (tick > map[id] || !IsAlive(living, id)) map.Remove(id);
    }

    void Set(CharacterId id, string name)
    {
        Protected = id;
        ProtectedName = name;
    }

    void ClearQuestion()
    {
        Asking = CharacterId.None;
        AskingName = "";
        AskedAt = -1;
    }

    static bool IsAlive(IReadOnlyList<Survivor> living, CharacterId id)
    {
        if (id == CharacterId.None) return false;
        foreach (var s in living) if (s.Id == id) return true;
        return false;
    }

    /// <summary>For the F10 row and the log.</summary>
    public string Describe(long tick) =>
        Asking != CharacterId.None ? $"asking about {AskingName}" :
        Quiet(tick) ? $"{ProtectedName} is being rescued" :
        Protected != CharacterId.None ? $"protecting {ProtectedName}" : "protecting nobody";

    /// <summary>The cause the death patch saw, for the question's wording.</summary>
    public DeathCause Cause { get; set; }
}
