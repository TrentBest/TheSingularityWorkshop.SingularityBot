using SC2APIProtocol;

namespace SingularityBot.Behavior;

/// <summary>Terran race composition with an explicit Commander-owned policy roster.</summary>
public sealed class SingularityTerran : ITerran
{
    public Race Race => SC2APIProtocol.Race.Terran;
    public string Id => "singularity.race.terran.v1";
    public TerranCommander Commander { get; } = new();

    // Compatibility views preserve existing consumers while the live runtime
    // migrates to the explicit Commander ownership boundary.
    public EconomyAdvisor Economy => Commander.Economy;
    public IntelligenceAdvisor Intelligence => Commander.Intelligence;
    public ScoutingAdvisor Scouting => Commander.Scouting;
}

/// <summary>Zerg race composition. Race-specific behavior is added here, not to the protocol shell.</summary>
public sealed class SingularityZerg : IZerg
{
    public Race Race => SC2APIProtocol.Race.Zerg;
    public string Id => "singularity.race.zerg.v1";
}

/// <summary>Protoss race composition. Race-specific behavior is added here, not to the protocol shell.</summary>
public sealed class SingularityProtoss : IProtoss
{
    public Race Race => SC2APIProtocol.Race.Protoss;
    public string Id => "singularity.race.protoss.v1";
}
