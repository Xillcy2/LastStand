// The game's namespaces and names the source uses, settled in one place. One build for the newest Meitou only (since 3.1.0: the Classic layout of
// 0.17.1 and older and its separate build are gone; the "classic:" notes say where an old game had a type, for reading old notes).
global using Meitou.Game.Ui;                                    // classic: Meitou.Ui (Meitou.Ui.dll)
global using Meitou.Simulation.Population;                      // classic: PopulationData, PopulationSystem, TownSite in Meitou.Simulation
global using Meitou.Simulation.Factions;                        // classic: IWorldStates in Meitou.Simulation
global using Meitou.Simulation.Player;                          // classic: TownKnowledge in Meitou.Simulation
global using GameKey = Meitou.Game.Host.Input.Key;              // classic: Meitou.Engine.Input.Key (Meitou.Engine.dll)
global using GameClock = Meitou.Simulation.Session.SimulationClock;   // classic: Meitou.Engine.Time.SimulationClock (Meitou.Engine.dll)

namespace LastStand;

/// <summary>
/// The record types read, by their name in each layout (the modern game renamed FcsRecordType's members, TOWN -> Town...; the values are the same,
/// so both builds compile to the same numbers).
/// </summary>
static class Rec
{
    internal const Meitou.Data.Fcs.FcsRecordType Race = Meitou.Data.Fcs.FcsRecordType.Race;
    internal const Meitou.Data.Fcs.FcsRecordType Town = Meitou.Data.Fcs.FcsRecordType.Town;
    internal const Meitou.Data.Fcs.FcsRecordType SquadTemplate = Meitou.Data.Fcs.FcsRecordType.SquadTemplate;
    internal const Meitou.Data.Fcs.FcsRecordType WorldEventState = Meitou.Data.Fcs.FcsRecordType.WorldEventState;
}

/// <summary>Names of game members found by reflection that differ between the layouts.</summary>
static class Layout
{
    /// <summary>The build, for log lines.</summary>
    internal const string Name = "newest-Meitou";
    /// <summary>GameHost's world session field (internal; was the private <c>session</c>).</summary>
    internal const string SessionField = "Session";
    /// <summary>GameHost's player interface field (internal; was the private <c>player</c>).</summary>
    internal const string PlayerField = "Player";
}
