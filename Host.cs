using System.Reflection;
using HarmonyLib;
using Meitou.Simulation;

namespace LastStand;

/// <summary>
/// The window-thread side: pausing while the box is open and moving the camera. Reached through a postfix on the game's once-a-frame
/// <c>WorldNews.Pump</c> (internal, main thread, between ticks; <c>GameHost.WorldNews</c> before Meitou 0.27.0), whose own host gives the session
/// clock and the player interface.
/// Everything here is reflection on internal game types, found once by name; whatever is missing only turns its own feature off (logged once).
/// </summary>
static class Host
{
    internal const string HostType = "Meitou.Game.GameHost";
    internal const string NewsType = "Meitou.Game.Host.WorldNews";
    internal const string NewsMethod = "Pump";

    static FieldInfo? sessionField, playerField, newsHost;
    static PropertyInfo? clockProperty, flyToProperty, followProperty;
    static MethodInfo? centreOn;
    static bool looked;
    internal static string Status { get; private set; } = "not run yet";

    // Requests from the simulation side (written in a serial tick step or the UI action, read here): a new question, a finished rescue.
    static long seenQuestion;
    static long seenRescue;
    static bool pausedByUs;
    static object? pausedFor;
    /// <summary>Last Stand paused the game for the open question (the box says so).</summary>
    internal static bool PausedByUs => pausedByUs;
    static CharacterId pendingFlight = CharacterId.None;
    static long flightAfterTick;

    /// <summary>The members, found by name in MeitouClient.dll. Null entries switch their feature off.</summary>
    internal static void Find()
    {
        if (looked) return;
        looked = true;
        var host = AccessTools.TypeByName(HostType);
        sessionField = host is null ? null : AccessTools.Field(host, Layout.SessionField);
        playerField = host is null ? null : AccessTools.Field(host, Layout.PlayerField);
        clockProperty = sessionField is null ? null : AccessTools.Property(sessionField.FieldType, "Simulation");
        newsHost = host is null ? null : AccessTools.TypeByName(NewsType)?.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(f => f.FieldType == host);
        var ui = playerField?.FieldType;
        flyToProperty = ui is null ? null : AccessTools.Property(ui, "FlyTo");
        followProperty = ui is null ? null : AccessTools.Property(ui, "Follow");
        centreOn = ui is null ? null : AccessTools.Method(ui, "CentreOn", [typeof(CharacterId), typeof(bool)]);
        var missing = Missing().ToList();
        Status = missing.Count == 0 ? "pause and camera ready" : $"missing {string.Join(", ", missing)}";
    }

    internal static IEnumerable<string> Missing()
    {
        if (sessionField is null) yield return "GameHost." + Layout.SessionField;
        if (playerField is null) yield return "GameHost." + Layout.PlayerField;
        if (clockProperty is null) yield return "WorldSession.Simulation";
        if (centreOn is null) yield return "PlayerInterface.CentreOn";
        if (newsHost is null) yield return "WorldNews' GameHost";
    }

    internal static MethodBase? NewsTarget() => AccessTools.TypeByName(NewsType) is { } t ? AccessTools.Method(t, NewsMethod, Type.EmptyTypes) : null;

    /// <summary>The game host of the hooked WorldNews (the frame hook's instance); null when this game lacks the field.</summary>
    internal static object? HostOf(object news) => newsHost?.GetValue(news);

    /// <summary>Once a frame, main thread.</summary>
    internal static void Frame(object gameHost)
    {
        if (LastStandSystem.Current is not { } system) return;
        var o = Options.Current;
        var question = system.Question;
        object? clock = null;
        try { clock = clockProperty?.GetValue(sessionField?.GetValue(gameHost)); } catch { }
        if (question is { } q && q.Serial != seenQuestion)
        {
            seenQuestion = q.Serial;
            if (o.Pause && !o.AutoRespawn && clock is GameClock c && c.Speed > 0)
            {
                c.Pause();
                pausedByUs = true;
                pausedFor = system;
            }
            if (o.CameraFollows) Centre(gameHost, q.Id, follow: false);
        }
        // Paused for a question that is gone (a save was loaded meanwhile): carry on, or the new world would stay paused with no box.
        if (pausedByUs && (question is null || !ReferenceEquals(system, pausedFor)))
        {
            pausedByUs = false;
            if (clock is GameClock idle && idle.Speed == 0) idle.PauseKey();
        }
        // The player carried on by hand while the box is open: the pause is theirs now.
        if (pausedByUs && clock is GameClock running && running.Speed > 0) pausedByUs = false;
        if (system.RescueSerial != seenRescue)
        {
            seenRescue = system.RescueSerial;
            if (o.CameraFollows && system.LastRescued is { } id)
            {
                pendingFlight = id;
                flightAfterTick = system.LastRescueTick + 3;   // the move lands next tick; the snapshot a tick or two later
            }
        }
        if (pendingFlight != CharacterId.None && LastStandMod.Context?.Tick >= flightAfterTick)
        {
            var id = pendingFlight;
            pendingFlight = CharacterId.None;
            Fly(gameHost, id);
        }
    }

    /// <summary>
    /// The player answered (UI action, main thread): carry on at the speed the pause stored, as Space would, whoever paused (a mod's commands wait
    /// while the game is paused, so an answer given paused would do nothing until then). A menu's pause is not touched.
    /// </summary>
    internal static void Answered(object? gameHost)
    {
        pausedByUs = false;
        try
        {
            if (gameHost is not null && clockProperty?.GetValue(sessionField?.GetValue(gameHost)) is GameClock c && c.Speed == 0) c.PauseKey();
        }
        catch (Exception e) { LastStandMod.Context?.LogError($"could not carry on after the pause: {e.Message}"); }
    }

    /// <summary>The last host seen (for the UI actions, which run on the same thread).</summary>
    internal static object? LastHost { get; private set; }

    internal static void Seen(object gameHost) => LastHost = gameHost;

    static void Centre(object gameHost, CharacterId id, bool follow)
    {
        try
        {
            if (playerField?.GetValue(gameHost) is { } ui) centreOn?.Invoke(ui, [id, follow]);
        }
        catch (Exception e) { LastStandMod.Context?.LogError($"could not move the camera: {e.GetBaseException().Message}"); }
    }

    /// <summary>The game's own camera flight to a character (Advanced settings "Character flights"), else a cut that follows them.</summary>
    static void Fly(object gameHost, CharacterId id)
    {
        try
        {
            if (playerField?.GetValue(gameHost) is not { } ui) return;
            if (flyToProperty?.GetValue(ui) is Func<CharacterId, bool> fly && fly(id)) return;
            centreOn?.Invoke(ui, [id, true]);
        }
        catch (Exception e) { LastStandMod.Context?.LogError($"could not move the camera: {e.GetBaseException().Message}"); }
    }

    /// <summary>A new world: nothing pending from the last one.</summary>
    internal static void Reset()
    {
        pendingFlight = CharacterId.None;
        pausedByUs = false;
        seenQuestion = 0;
        seenRescue = 0;
    }
}

/// <summary>The once-a-frame hook (applied by hand in <see cref="LastStandMod"/>, the target being in MeitouClient.dll).</summary>
static class HostFrame
{
    internal static void Postfix(object __instance)
    {
        if (Host.HostOf(__instance) is not { } gameHost) return;
        Host.Seen(gameHost);
        try { Host.Frame(gameHost); }
        catch (Exception e) { LastStandMod.Context?.LogError($"host frame: {e.Message}"); }
    }
}
