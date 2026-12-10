using System.Runtime.CompilerServices;
using Meitou.Modding;

namespace LastStand;

/// <summary>Where a rescued person wakes up when the player does not pick a town in the box.</summary>
public enum WakePlace { Nearest, Random, Outpost }

/// <summary>
/// The settings as the mod reads them: one immutable object, replaced as a whole when a setting changes (<see cref="SettingsPage"/>, the game's
/// Settings &gt; Mod settings page). Read anywhere through <see cref="Current"/>.
/// </summary>
public sealed record Options
{
    public static volatile Options Current = new();

    public bool Enabled { get; init; } = true;
    /// <summary>Respawn at once, without asking.</summary>
    public bool AutoRespawn { get; init; }
    /// <summary>Pause the game while the question is open (and carry on when it is answered).</summary>
    public bool Pause { get; init; } = true;
    public WakePlace WakeUpIn { get; init; } = WakePlace.Nearest;
    /// <summary>Only towns on the player's map, while there is one; else any safe town.</summary>
    public bool KnownTownsOnly { get; init; } = true;
    /// <summary>Respawns per playthrough; 0 = no limit.</summary>
    public int RespawnLimit { get; init; }
    /// <summary>Percent of the player's money the rescuer takes (0 to 100).</summary>
    public int MedicFee { get; init; }
    /// <summary>What they carried (not what they wear) stays on the ground where they fell.</summary>
    public bool LeaveBelongings { get; init; }
    public bool HealLimbs { get; init; } = true;
    /// <summary>The player's animals near the fallen person wake up beside them.</summary>
    public bool BringAnimals { get; init; } = true;
    /// <summary>The camera goes to the fallen person, and with them to the town.</summary>
    public bool CameraFollows { get; init; } = true;

    /// <summary>One line for the log.</summary>
    public string Describe() => !Enabled ? "off" : string.Join(", ", new[]
    {
        AutoRespawn ? "respawns without asking" : Pause ? "asks (pausing)" : "asks",
        WakeUpIn switch { WakePlace.Random => "random safe town", WakePlace.Outpost => "own outpost first", _ => "nearest safe town" },
        KnownTownsOnly ? "towns on the map first" : "any town",
        RespawnLimit > 0 ? $"{RespawnLimit} respawn(s) per playthrough" : "no respawn limit",
        MedicFee > 0 ? $"medic takes {MedicFee}% of your cats" : "free",
        LeaveBelongings ? "belongings left behind" : "belongings kept",
        HealLimbs ? "limbs restored" : "limbs not restored",
        BringAnimals ? "animals come along" : "animals stay",
    });
}

/// <summary>
/// Last Stand's group on the game's Settings &gt; Mod settings page (<c>ModContext.AddSettings</c>). The game sets these properties on the window
/// thread (also while paused) and keeps the player's values in meitou.user.json; each change replaces <see cref="Options.Current"/> at once. The
/// property names are the saved keys: renaming one loses the player's value.
/// </summary>
public sealed class SettingsPage
{
    internal static readonly string[] WhenChoices = ["Ask me", "Respawn at once"];
    internal static readonly string[] WakeChoices = ["The nearest safe town", "A random safe town", "Your own outpost"];

    [Setting("Last Stand", Hint = "Off: your last living person dies as in the game.")]
    public bool Enabled { get; set; } = true;

    [Setting("When your last person falls", Options = ["Ask me", "Respawn at once"],
        Hint = "Ask me: a box asks whether they wake up in a town or die. Respawn at once: no box.")]
    public string WhenFallen { get; set; } = WhenChoices[0];

    [Setting("Pause while asking", Hint = "The game pauses when the box opens and carries on when you answer.")]
    public bool Pause { get; set; } = true;

    [Setting("Wake up in", Options = ["The nearest safe town", "A random safe town", "Your own outpost"],
        Hint = "Safe: standing, held by a faction that isn't hostile to you or your race, where they have no bounty. Outpost: yours if one stands, else the nearest town. The box lets you pick another.")]
    public string WakeUpIn { get; set; } = WakeChoices[0];

    [Setting("Towns on your map first", Hint = "Only towns you have found (on your map), while there is one. Off: any safe town in the world.")]
    public bool KnownTownsOnly { get; set; } = true;

    [Setting("Respawns per playthrough", Min = 0, Max = 20, Step = 1, Hint = "0 means no limit. Once they are used up, death is final. The count is saved with your game.")]
    public int RespawnLimit { get; set; }

    [Setting("Medic's fee", Min = 0, Max = 100, Step = 5, Hint = "The share of your cats (in %) the stranger who carried them to town keeps. 0: free.")]
    public int MedicFee { get; set; }

    [Setting("Belongings stay where they fell", Hint = "What they carried (not what they wear) is left on the ground where they fell. Go back for it, if you dare.")]
    public bool LeaveBelongings { get; set; }

    [Setting("Restore lost limbs", Hint = "A respawn also gives back cut-off arms and legs. Fitted prosthetics stay.")]
    public bool HealLimbs { get; set; } = true;

    [Setting("Animals come along", Hint = "Your animals within 300 m of them wake up beside them in the town.")]
    public bool BringAnimals { get; set; } = true;

    [Setting("Camera follows", Hint = "The camera goes to them when they fall, and to the town they wake up in.")]
    public bool CameraFollows { get; set; } = true;

    /// <summary>The settings as the mod reads them.</summary>
    public Options ToOptions() => new()
    {
        Enabled = Enabled,
        AutoRespawn = WhenFallen == WhenChoices[1],
        Pause = Pause,
        WakeUpIn = (WakePlace)Math.Max(0, Array.IndexOf(WakeChoices, WakeUpIn)),
        KnownTownsOnly = KnownTownsOnly,
        RespawnLimit = RespawnLimit,
        MedicFee = MedicFee,
        LeaveBelongings = LeaveBelongings,
        HealLimbs = HealLimbs,
        BringAnimals = BringAnimals,
        CameraFollows = CameraFollows,
    };

    /// <summary>
    /// Registers the page and returns its values (the player's saved ones are set before AddSettings returns); every change is published again.
    /// Null when the page refuses the settings (logged; the mod then uses the defaults).
    /// </summary>
    public static Options? Register(ModContext c, Action<string> logError)
    {
        try { return RegisterNative(c); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            logError($"Mod settings page refused Last Stand's settings ({e.Message}): using the defaults");
            return null;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static Options RegisterNative(ModContext c)
    {
        var page = new SettingsPage();
        var group = c.AddSettings(page);
        group.Changed += _ => Options.Current = page.ToOptions();
        return page.ToOptions();
    }
}
