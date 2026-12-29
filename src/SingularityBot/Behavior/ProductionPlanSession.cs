using SC2APIProtocol;

namespace SingularityBot.Behavior;

/// <summary>
/// Match-scoped composition root for the FSM_API production plan, demand
/// projection, intent latch, and action coordinator. It deliberately does not
/// transfer live command ownership: the host must still observe and explicitly
/// hand off a lane before coordinator preparation or submission is permitted.
/// </summary>
public sealed class ProductionPlanSession : IDisposable
{
    private readonly ProductionDemandPlanAdapter _demandAdapter = new();
    private readonly Sc2RaceProductionProfileCatalog _profiles;
    private bool _disposed;

    public ProductionPlanSession(Sc2RaceProductionProfileCatalog profiles)
    {
        _profiles = profiles ?? throw new ArgumentNullException(nameof(profiles));
        IntentBuffer = new ProductionIntentBuffer();
        PlanRuntime = new ProductionPlanRuntime(intent =>
        {
            if (!IntentBuffer.Enqueue(intent))
                throw new InvalidOperationException(
                    $"Production intent '{intent.StepId}' conflicts with an outstanding intent.");
        });
        ProducerReservations = new ProductionProducerReservationLedger();
        try
        {
            ActionCoordinator = new ProductionActionCoordinator(_profiles, ProducerReservations);
        }
        catch
        {
            PlanRuntime.Dispose();
            IntentBuffer.Clear();
            throw;
        }
    }

    public ProductionPlanRuntime PlanRuntime { get; }
    public ProductionIntentBuffer IntentBuffer { get; }
    public ProductionProducerReservationLedger ProducerReservations { get; }
    public ProductionActionCoordinator ActionCoordinator { get; }

    /// <summary>
    /// Synchronizes strategic demand into stable FSM_API objectives. This only
    /// composes intent; it does not apply observation eligibility, prepare actions,
    /// or change the current host/controller ownership boundary.
    /// </summary>
    public ProductionDemandPlanSyncResult SyncDemands(
        ProductionDemandLedger demands,
        Sc2GameDataCatalog gameData,
        Race actualRace)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _demandAdapter.Apply(
            demands,
            PlanRuntime,
            gameData,
            _profiles,
            actualRace);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ActionCoordinator.Dispose();
        IntentBuffer.Clear();
        PlanRuntime.Dispose();
    }
}
