using HarmonyLib;
using Meitou.Simulation.Bodies;

namespace LastStand;

/// <summary>
/// The body patches. <c>MedicalState.Die</c> is the only place a character dies (a vital part destroyed, blood loss, starvation, butchering, eaten
/// alive); while its cause lasts the game calls it again every tick, so skipping it keeps the person at death's door, and letting it through later
/// kills them as the game would have.
/// </summary>
static class Patches
{
    /// <summary>The members patched, by name; a missing one turns the mod off with a log line instead of a crash.</summary>
    internal static readonly (Type Type, string Method)[] Targets =
    [
        (typeof(MedicalState), "Die"),
        (typeof(MedicalState), nameof(MedicalState.Decapitate)),
        (typeof(MedicalState), nameof(MedicalState.BeingEaten)),
    ];

    internal static IEnumerable<string> Missing() => Targets.Where(t => AccessTools.Method(t.Type, t.Method) is null).Select(t => $"{t.Type.Name}.{t.Method}");
}

/// <summary>Skips the protected person's death and records its cause (runs in the parallel body step: at most one person is protected, so one writer).</summary>
[HarmonyPatch(typeof(MedicalState), "Die")]
static class SkipDeath
{
    static bool Prefix(MedicalState __instance, DeathCause cause) => LastStandSystem.Current?.Catches(__instance, cause) != true;
}

/// <summary>No head comes off a protected person who did not die.</summary>
[HarmonyPatch(typeof(MedicalState), nameof(MedicalState.Decapitate))]
static class KeepHead
{
    static bool Prefix(MedicalState __instance) => __instance.Dead || LastStandSystem.Current?.Protects(__instance) != true;
}

/// <summary>
/// A protected person eaten past the point of death: the meal is not over (the game would post "has been eaten alive" on every bite, and a meal
/// that is over ends the captor's job as if they had died).
/// </summary>
[HarmonyPatch(typeof(MedicalState), nameof(MedicalState.BeingEaten))]
static class NotEatenYet
{
    static void Postfix(MedicalState __instance, ref bool __result)
    {
        if (__result && !__instance.Dead && LastStandSystem.Current?.Protects(__instance) == true) __result = false;
    }
}
