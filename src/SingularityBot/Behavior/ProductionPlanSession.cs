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
    private readonly ProductionPlanObservationAdapter _observationAdapter = new();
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
    public ProductionActionSubmissionRouter SubmissionRouter { get; } = new();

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

    /// <summary>
    /// Applies the current normalized match observation to every active objective.
    /// Rules and units-per-order values come only from the selected race profiles;
    /// the adapter supplies facts but does not transfer command ownership.
    /// </summary>
    public void ApplyObservation(
        global::SingularityBot.Observation.NormalizedObservation observation,
        Sc2GameDataCatalog gameData,
        Race actualRace,
        BuildJobRuntime buildJobs,
        IReadOnlySet<ulong> unavailableProducerTags)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(gameData);
        ArgumentNullException.ThrowIfNull(buildJobs);
        ArgumentNullException.ThrowIfNull(unavailableProducerTags);

        var raceProfiles = _profiles.Profiles
            .Where(profile => profile.Race == actualRace)
            .GroupBy(profile => profile.TargetUnit, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1)
            .Select(group => group.Single())
            .ToArray();
        var rules = raceProfiles.ToDictionary(
            profile => profile.TargetUnit,
            profile => new ProductionObservationRule(
                profile.TargetUnit,
                profile.ProducerUnit,
                profile.RequiredCompletedUnits,
                profile.AdditionalProducerUnits,
                profile.RequiresPoweredProducer),
            StringComparer.OrdinalIgnoreCase);
        var unitsPerOrder = raceProfiles.ToDictionary(
            profile => profile.TargetUnit,
            profile => profile.UnitsPerOrder,
            StringComparer.OrdinalIgnoreCase);

        _observationAdapter.Apply(
            PlanRuntime,
            observation,
            gameData,
            buildJobs,
            unavailableProducerTags,
            rules,
            ActionCoordinator.ReservedMinerals,
            ActionCoordinator.ReservedVespene,
            ActionCoordinator.ReservedFood,
            unitsPerOrder);
    }


    /// <summary>
    /// Releases host intent latches only after FSM_API has retired a coordinator
    /// batch as observed or explicitly rejected. Call after the shared production
    /// processing group has advanced; accepted or unknown results remain pending.
    /// </summary>
    public int ReconcileTerminalCoordinatorIntents()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var terminalStepIds = ActionCoordinator.Diagnostics
            .Where(batch => batch.Status is ProductionActionBatchStatus.Observed or
                ProductionActionBatchStatus.Rejected)
            .Select(batch => batch.StepId)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var resolved = 0;
        foreach (var stepId in terminalStepIds)
        {
            if (!IntentBuffer.Contains(stepId))
                continue;

            if (PlanRuntime.TryGetStep(stepId, out var step))
                step.ResolveSubmission();

            if (IntentBuffer.Resolve(stepId))
                resolved++;
        }

        return resolved;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SubmissionRouter.Clear();
        ActionCoordinator.Dispose();
        IntentBuffer.Clear();
        PlanRuntime.Dispose();
    }
}
