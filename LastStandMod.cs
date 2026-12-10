using HarmonyLib;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Ragdolls;

namespace LastStand;

/// <summary>
/// Last Stand: when the player's last living person would die, the death is held off and the player chooses: wake up in a safe town (healed,
/// carried there by a stranger, at a price if set) or let them die. See README.txt and docs/improvements-2026-11-05.md.
/// </summary>
public sealed class LastStandMod : IMod
{
    internal static ModContext? Context;
    internal static bool NativeSettings;

    public void Initialize(ModContext c)
    {
        Context = c;
        if (Patches.Missing().ToList() is { Count: > 0 } missing)
        {
            c.LogError($"this game lacks {string.Join(", ", missing)}: Last Stand is off (it needs a rebuild for this version)");
            return;
        }
        if (SettingsPage.Register(c, c.LogError) is { } native)
        {
            NativeSettings = true;
            Options.Current = native;
        }
        else Options.Current = new Options();   // the page refused the settings (logged): the defaults

        c.AddSystem("last stand", build =>
        {
            Host.Reset();
            return LastStandSystem.Current = new LastStandSystem(build.Data, c.RngPurpose, build.Find<CarrySystem>(), build.Find<PopulationSystem>(),
                build.Find<RagdollSystem>(), c);
        }, SystemAnchor.End);
        c.Harmony.PatchAll(typeof(LastStandMod).Assembly);

        // The window side (pause, camera, keys): optional, each part off on its own if this game lacks what it needs.
        Host.Find();
        var parts = new List<string>();
        if (Host.NewsTarget() is { } news)
        {
            c.Harmony.Patch(news, postfix: new HarmonyMethod(typeof(HostFrame), nameof(HostFrame.Postfix)));
            parts.Add(Host.Status);
        }
        else parts.Add("no pause or camera (WorldNews.Pump not found)");
        if (Keys.Target() is { } uiKey)
        {
            c.Harmony.Patch(uiKey, prefix: new HarmonyMethod(typeof(Keys), nameof(Keys.Prefix)));
            parts.Add("keys ready");
        }
        else parts.Add("no keys (PlayerInterface.UiKey not found)");

        c.AddUi(new LastStandUi());
        c.AddDebugCommand("Last stand: status", d => LastStandSystem.Current?.Status(d.Tick) ?? "Last stand: no world yet");
        c.AddDebugCommand("Last stand: make the protected person fall", Test.Run);
        c.Log($"ready: {Options.Current.Describe()}; settings {(NativeSettings ? "on the Mod settings page" : "the defaults (the Mod settings page refused them)")}; {string.Join(", ", parts)}");
    }
}

/// <summary>
/// The F10 test row: a mortal blow to the protected person, so the box opens without a fight. Refuses anyone else (on them it would be a real death).
/// </summary>
static class Test
{
    internal static string Run(DebugCommandContext d)
    {
        if (LastStandSystem.Current is not { } system) return "Last stand: no world yet";
        if (!Options.Current.Enabled) return "Last stand: switched off on the Mod settings page; nothing done";
        var target = system.ProtectedForTest;
        if (target == CharacterId.None) return "Last stand: nobody is protected right now (no respawns left?); nothing done";
        if (system.LivingForTest != 1)
            return $"Last stand: {system.LivingForTest} of your people are alive; the test only runs with one left (with more it would be a real death)";
        if (d.Selected.Count > 0 && !d.Selected.Contains(target))
            return $"Last stand: the person protected is {system.ProtectedNameForTest}, not the one selected; select them (or nobody) to test";
        d.Enqueue(new LastStandTest(target) { Tick = d.Tick + 1 });
        return $"Last stand: {system.ProtectedNameForTest} takes a mortal blow; the question should open";
    }
}

/// <summary>The F10 test: a mortal blow to this person, if they are still the one protected when it lands.</summary>
public sealed record LastStandTest(CharacterId Target) : SimCommand;

/// <summary>Enter wakes them up in the chosen town, Left and Right step through the towns, while the box is open and no menu is.</summary>
static class Keys
{
    static System.Reflection.PropertyInfo? modal;

    internal static System.Reflection.MethodBase? Target()
    {
        var ui = AccessTools.TypeByName("Meitou.Game.PlayerInterface");
        modal = ui is null ? null : AccessTools.Property(ui, "ModalOpen");
        return ui is null ? null : AccessTools.Method(ui, "UiKey", [typeof(GameKey), typeof(bool), typeof(bool)]);
    }

    internal static bool Prefix(object __instance, GameKey key, ref bool __result)
    {
        try
        {
            if (Answers.Showing is null || modal?.GetValue(__instance) is true) return true;
            switch (key)
            {
                case GameKey.Enter: Answers.Send(true); break;
                case GameKey.Left: Answers.Step(-1); break;
                case GameKey.Right: Answers.Step(+1); break;
                default: return true;
            }
            __result = true;
            return false;
        }
        catch { return true; }
    }
}
