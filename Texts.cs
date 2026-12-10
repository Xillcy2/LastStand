using Meitou.Simulation.Bodies;

namespace LastStand;

/// <summary>
/// Every sentence the player reads, in one place (the box, the messages, the F10 row). Plain ASCII: the game's fonts have no symbols beyond it.
/// </summary>
public static class Texts
{
    /// <summary>The box's second line: how they are dying.</summary>
    public static string Cause(DeathCause cause) => cause switch
    {
        DeathCause.BloodLoss => "Bleeding out.",
        DeathCause.Starvation => "Starving to death.",
        DeathCause.Eaten => "Being eaten alive.",
        DeathCause.Butchered => "Being butchered.",
        _ => "Mortally wounded.",
    };

    public static string Fallen(string name) => $"{name} has fallen";

    /// <summary>How far, for the box: metres (to 10 m) under a kilometre, else kilometres with one decimal (10 world units a metre).</summary>
    public static string Distance(float units)
    {
        float m = units / Destinations.UnitsPerMetre;
        return m < 995 ? $"{Math.Max(10, (int)MathF.Round(m / 10) * 10)} m" : (m / 1000).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " km";
    }

    /// <summary>The respawns line: null without a limit.</summary>
    public static string? RespawnsLeft(long? left) => left switch
    {
        null => null,
        0 => "No respawns left: this death is final.",
        1 => "This is the last respawn.",
        _ => $"{left} respawns left.",
    };

    /// <summary>The price line in the box: null when waking up costs nothing.</summary>
    public static string? Price(long fee, bool belongings)
    {
        var parts = new List<string>();
        if (fee > 0) parts.Add($"the medic keeps {fee} cats");
        if (belongings) parts.Add("what they carry stays where they fell");
        return parts.Count == 0 ? null : "Price: " + string.Join(", and ", parts) + ".";
    }

    /// <summary>Who carried them, by <c>variant</c> (a roll of the rescue): the first is the plain one.</summary>
    static readonly string[] Rescuers =
    [
        "A stranger found {0} half-dead and carried them to {1}.",
        "A passing caravan picked {0} up off the sand and left them in {1}.",
        "A wandering doctor stitched {0} up and brought them to {1}.",
        "Some drifters dragged {0} to {1}, hoping for a reward.",
    ];

    /// <summary>The message after a rescue. <paramref name="variant"/> picks who carried them (any number; 0 is the plain wording).</summary>
    public static string WokeUp(string name, string town, DeathCause cause, long fee, int dropped, int animals, long? left, int variant = 0)
    {
        string how = cause switch
        {
            DeathCause.Starvation => $"A stranger found {name} starving, fed them and carried them to {town}.",
            DeathCause.Eaten => $"{name} was dragged away half-eaten and wakes up in {town}.",
            _ => string.Format(Rescuers[(variant % Rescuers.Length + Rescuers.Length) % Rescuers.Length], name, town),
        };
        var extra = new List<string>();
        if (fee > 0) extra.Add($"The medic kept {fee} cats.");
        if (dropped > 0) extra.Add(dropped == 1 ? "One thing they carried stays where they fell." : $"{dropped} things they carried stay where they fell.");
        if (animals > 0) extra.Add(animals == 1 ? "Their animal followed them." : $"Their {animals} animals followed them.");
        if (left is { } l) extra.Add(l switch { 0 => "That was the last respawn.", 1 => "1 respawn left.", _ => $"{l} respawns left." });
        return extra.Count == 0 ? how : how + " " + string.Join(" ", extra);
    }

    public static string Died(string name) => $"{name} has met their end.";
    public static string PulledThrough(string name) => $"{name} pulled through.";
    public static string HealedInPlace(string name) => $"{name} is held and can't be moved; they were patched up where they lie.";
    public static string NoTown(string name) => $"No safe town for {name} to wake up in; they were patched up where they lie.";
}
