namespace SingularityBot.Behavior;

/// <summary>
/// First executable Terran command-owner boundary. It owns the Terran policy
/// specialists and their phase allocation; opening, macro, production and
/// tactical controllers remain in the shared bot engine until separately moved.
/// </summary>
public sealed class TerranCommander
{
    public const string StableId = "singularity.commander.terran.v1";

    private readonly IReadOnlyList<IStrategicAdvisor> _advisors;

    public string Id => StableId;
    public EconomyAdvisor Economy { get; } = new();
    public IntelligenceAdvisor Intelligence { get; } = new();
    public ScoutingAdvisor Scouting { get; } = new();

    /// <summary>
    /// Read-only policy roster owned by this Commander. Scouting is an
    /// Intelligence-domain specialist and is scheduled with that domain.
    /// </summary>
    public IReadOnlyList<IStrategicAdvisor> Advisors => _advisors;

    public TerranCommander()
    {
        _advisors = Array.AsReadOnly<IStrategicAdvisor>(
            new IStrategicAdvisor[] { Economy, Intelligence, Scouting });
    }

    /// <summary>Applies the current match phase consistently to every owned advisor.</summary>
    public void SetPhase(GamePhase phase)
    {
        foreach (var advisor in _advisors)
            advisor.CurrentPhase = phase;
    }
}
