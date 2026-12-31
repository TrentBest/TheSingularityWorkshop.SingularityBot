using SC2APIProtocol;
using SingularityBot.Observation;
using TheSingularityWorkshop.FSM_API;

namespace SingularityBot.Behavior;

public enum ProductionActionResultDisposition
{
    Unknown,
    Accepted,
    Rejected
}

/// <summary>
/// Explicit declaration of who owns the live production command lane. The
/// coordinator may prepare actions only after the host has transferred exclusive
/// ownership; merely having no active opener is not sufficient.
/// </summary>
public enum ProductionActionOwnership
{
    ActiveOpener,
    LegacyControllers,
    CoordinatorExclusive
}

public enum ProductionActionBatchStatus
{
    Reserved,
    Submitted,
    PartiallyResolved,
    AwaitingObservation,
    Observed,
    Rejected,
    Cancelled,
    Blocked
}

public sealed record ProductionActionItemSnapshot(
    ulong ProducerTag,
    ProductionActionResultDisposition Result,
    bool Observed);

public sealed record ProductionActionBatchSnapshot(
    string StepId,
    string ModeId,
    ProductionActionBatchStatus Status,
    IReadOnlyList<ProductionActionItemSnapshot> Actions,
    uint ReservedMinerals,
    uint ReservedVespene,
    float ReservedFood,
    string Diagnostic);

/// <summary>
/// Isolated, match-local production action preparation and batch-resolution
/// boundary. It reserves producers/resources and aggregates per-action evidence;
/// the host remains responsible for actually submitting actions and registering
/// each action with its existing result router.
/// </summary>
public sealed class ProductionActionCoordinator : IDisposable
{
    private const string FsmName = "SingularityBot.ProductionActionBatch";
    private const string Reserved = "Reserved";
    private const string Submitted = "Submitted";
    private const string PartiallyResolved = "PartiallyResolved";
    private const string AwaitingObservation = "AwaitingObservation";
    private const string Observed = "Observed";
    private const string Rejected = "Rejected";
    private static readonly object DefinitionSync = new();
    private static bool _definitionRegistered;
    private bool _disposed;
    private readonly Sc2RaceProductionProfileCatalog _profiles;
    private readonly ProductionProducerReservationLedger _producerReservations;
    private readonly Dictionary<string, PendingBatch> _active = new(StringComparer.Ordinal);
    private readonly List<DiagnosticEntry> _diagnostics = new();

    public ProductionActionCoordinator(
        Sc2RaceProductionProfileCatalog profiles,
        ProductionProducerReservationLedger producerReservations)
    {
        _profiles = profiles ?? throw new ArgumentNullException(nameof(profiles));
        _producerReservations = producerReservations ?? throw new ArgumentNullException(nameof(producerReservations));
        RegisterDefinition();
    }

    public uint ReservedMinerals => checked((uint)_active.Values.Aggregate(0UL, (total, batch) => checked(total + batch.ReservedMinerals)));
    public uint ReservedVespene => checked((uint)_active.Values.Aggregate(0UL, (total, batch) => checked(total + batch.ReservedVespene)));
    public float ReservedFood => _active.Values.Aggregate(0f, (total, batch) => total + batch.ReservedFood);

    public IReadOnlyList<ProductionActionBatchSnapshot> Diagnostics =>
        Array.AsReadOnly(_diagnostics.Select(entry => entry.CreateSnapshot()).ToArray());

    /// <summary>
    /// Resolves and translates one semantic intent. No mutation occurs until the
    /// complete producer batch has passed validation and can be reserved atomically.
    /// </summary>
    public bool TryPrepare(
        ProductionIntent intent,
        string modeId,
        Race actualRace,
        Sc2GameDataCatalog gameData,
        NormalizedObservation observation,
        IReadOnlySet<ulong> unavailableProducerTags,
        ProductionActionOwnership ownership,
        Func<UnitObservationFacts, bool>? hasPositivePowerEvidence,
        out Sc2RaceProductionTranslation translation,
        out string blockReason)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(intent);
        ArgumentNullException.ThrowIfNull(gameData);
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(unavailableProducerTags);

        translation = Sc2RaceProductionTranslation.Blocked("Intent has not been evaluated.");
        if (string.IsNullOrWhiteSpace(intent.StepId) ||
            string.IsNullOrWhiteSpace(intent.Target) ||
            string.IsNullOrWhiteSpace(intent.Producer))
            return Block(intent.StepId, modeId, "Intent identity is incomplete.", out translation, out blockReason);
        if (_active.ContainsKey(intent.StepId))
            return Block(intent.StepId, modeId, "This production step already owns an unresolved action batch.", out translation, out blockReason);
        if (ownership != ProductionActionOwnership.CoordinatorExclusive)
            return Block(intent.StepId, modeId,
                ownership == ProductionActionOwnership.ActiveOpener
                    ? "The active opener owns this mode; production-plan coordination is disabled until an explicit handoff."
                    : "Legacy production controllers still own this command lane; coordinator preparation requires an explicit exclusive handoff.",
                out translation, out blockReason);
        if (intent.DesiredRemainingUnits <= 0)
            return Block(intent.StepId, modeId, "Intent has no remaining production deficit.", out translation, out blockReason);
        if (intent.Lane != ProductionLane.Units)
            return Block(intent.StepId, modeId, "Building-lane production remains blocked until construction owns placement, worker reservation, job identity, and completion reconciliation.", out translation, out blockReason);

        if (!_profiles.TryResolveGameData(modeId, actualRace, gameData,
                out var profile, out var target, out var producer, out blockReason))
        {
            var profileError = blockReason;
            return Block(intent.StepId, modeId, profileError, out translation, out blockReason);
        }
        if (!string.Equals(intent.Target, profile.TargetUnit, StringComparison.OrdinalIgnoreCase) ||
            !profile.ProducerUnitNames.Contains(intent.Producer, StringComparer.OrdinalIgnoreCase) ||
            !string.Equals(intent.Producer, producer.Name, StringComparison.OrdinalIgnoreCase))
            return Block(intent.StepId, modeId, "Intent target/producer does not match the uniquely selected race profile and resolved producer.", out translation, out blockReason);
        if (!gameData.TryGetAbility(target.AbilityId, out _))
            return Block(intent.StepId, modeId, "Target training ability is absent from authoritative ResponseData.", out translation, out blockReason);

        // A profile marked as pending is descriptive, not authorization to execute.
        if (profile.Status.Contains("adapter pending", StringComparison.OrdinalIgnoreCase))
            return Block(intent.StepId, modeId, "The selected race profile is documented as pending adapter support.", out translation, out blockReason);

        var unavailable = unavailableProducerTags
            .Concat(_producerReservations.SnapshotReservedProducerTags())
            .ToHashSet();
        translation = Sc2RaceProductionActionTranslator.Translate(
            profile,
            target,
            producer,
            observation,
            intent.DesiredRemainingUnits,
            unavailable,
            hasPositivePowerEvidence,
            ReservedMinerals,
            ReservedVespene,
            ReservedFood);

        if (translation.IsBlocked)
        {
            var translationError = translation.BlockReason;
            return Block(intent.StepId, modeId, translationError, out translation, out blockReason);
        }
        if (translation.Actions.Count == 0 ||
            translation.Actions.Count != translation.ProducerTags.Count ||
            translation.ProducerTags.Distinct().Count() != translation.ProducerTags.Count)
            return Block(intent.StepId, modeId, "Translator returned an invalid action/producer batch.", out translation, out blockReason);
        if (!_producerReservations.TryReserveMany(intent.StepId, translation.ProducerTags))
            return Block(intent.StepId, modeId, "One or more translated producers were reserved by another production step.", out translation, out blockReason);

        var batch = new PendingBatch(
            this,
            intent.StepId,
            modeId,
            target.AbilityId,
            translation.Actions.ToArray(),
            translation.ProducerTags.ToArray(),
            AllocateShares(translation.ReservedMinerals, translation.Actions.Count),
            AllocateShares(translation.ReservedVespene, translation.Actions.Count),
            AllocateShares(translation.ReservedFood, translation.Actions.Count),
            translation.ReservedMinerals,
            translation.ReservedVespene,
            translation.ReservedFood);
        try
        {
            batch.Handle = BotFsmApi.Create.CreateInstance(
                FsmName, batch, UnitBehaviorCatalog.ProductionProcessingGroup);
        }
        catch
        {
            _producerReservations.Release(intent.StepId);
            throw;
        }
        _active.Add(intent.StepId, batch);
        _diagnostics.Add(new DiagnosticEntry(batch));
        blockReason = string.Empty;
        return true;
    }

    /// <summary>
    /// Cancels one prepared batch only while it is still locally reserved and
    /// has not been handed to the host. Submitted work cannot be rolled back.
    /// </summary>
    public bool CancelPreparedBatch(string stepId)
    {
        if (string.IsNullOrWhiteSpace(stepId) ||
            !_active.TryGetValue(stepId, out var batch) ||
            batch.SubmissionHandedOff ||
            batch.Handle.CurrentState != Reserved)
            return false;

        var snapshot = new ProductionActionBatchSnapshot(
            batch.StepId,
            batch.ModeId,
            ProductionActionBatchStatus.Cancelled,
            Array.AsReadOnly(batch.ActionsByProducer.OrderBy(pair => pair.Key)
                .Select(pair => new ProductionActionItemSnapshot(
                    pair.Key, pair.Value.Result, pair.Value.Observed)).ToArray()),
            batch.ReservedMinerals,
            batch.ReservedVespene,
            batch.ReservedFood,
            "Prepared batch cancelled before submission; producer and resource reservations released.");

        _diagnostics.Single(entry => entry.References(batch)).Complete(snapshot);
        _producerReservations.Release(batch.StepId);
        _active.Remove(batch.StepId);
        batch.IsValid = false;
        BotFsmApi.Interaction.DestroyInstance(batch.Handle);
        return true;
    }

    /// <summary>Marks the prepared batch as handed to the host submission list.</summary>
    public bool MarkSubmitted(string stepId)
    {
        if (!_active.TryGetValue(stepId, out var batch) ||
            batch.Handle.CurrentState != Reserved || batch.SubmissionHandedOff)
            return false;
        batch.SubmissionHandedOff = true;
        batch.Diagnostic = "Action batch handed to the host; awaiting correlated per-action results or observation.";
        return true;
    }

    /// <summary>
    /// Applies one correlated result after host submission. The host callback may
    /// arrive before the next FSM_API group tick, so submission ownership—not the
    /// lagging FSM state label—is the gate. Unknown/missing results are non-resolving.
    /// </summary>
    public bool ResolveActionResult(
        string stepId,
        ulong producerTag,
        ProductionActionResultDisposition disposition)
    {
        if (!_active.TryGetValue(stepId, out var batch) ||
            !batch.SubmissionHandedOff || batch.IsTerminal ||
            disposition == ProductionActionResultDisposition.Unknown ||
            !batch.ActionsByProducer.TryGetValue(producerTag, out var action) ||
            action.Result != ProductionActionResultDisposition.Unknown ||
            action.Observed)
            return false;

        action.Result = disposition;
        if (disposition == ProductionActionResultDisposition.Rejected)
            ReleaseAction(batch, producerTag);
        RefreshBatch(batch);
        return true;
    }

    /// <summary>
    /// Reconciles authoritative observation evidence for one producer after host
    /// submission. The host calls this only after matching the observed order to
    /// the target ability; this may precede the next FSM_API group tick.
    /// </summary>
    public bool ReconcileObservedProducerOrder(string stepId, ulong producerTag, uint observedAbilityId)
    {
        if (!_active.TryGetValue(stepId, out var batch) ||
            !batch.SubmissionHandedOff || batch.IsTerminal ||
            observedAbilityId != batch.TargetAbilityId ||
            !batch.ActionsByProducer.TryGetValue(producerTag, out var action) ||
            action.Observed || action.Result == ProductionActionResultDisposition.Rejected)
            return false;

        action.Observed = true;
        ReleaseAction(batch, producerTag);
        RefreshBatch(batch);
        return true;
    }

    private void ReleaseAction(PendingBatch batch, ulong producerTag)
    {
        _producerReservations.Release(batch.StepId, producerTag);
        var action = batch.ActionsByProducer[producerTag];
        batch.ReservedMinerals = checked(batch.ReservedMinerals - action.ReservedMinerals);
        batch.ReservedVespene = checked(batch.ReservedVespene - action.ReservedVespene);
        batch.ReservedFood = Math.Max(0, batch.ReservedFood - action.ReservedFood);
    }

    private static uint[] AllocateShares(uint total, int count)
    {
        var shares = new uint[count];
        var quotient = total / (uint)count;
        var remainder = total % (uint)count;
        for (var i = 0; i < count; i++)
            shares[i] = quotient + (i < remainder ? 1u : 0u);
        return shares;
    }

    private static float[] AllocateShares(float total, int count)
    {
        var shares = new float[count];
        var share = total / count;
        var allocated = 0f;
        for (var i = 0; i < count - 1; i++)
        {
            shares[i] = share;
            allocated += share;
        }
        shares[count - 1] = total - allocated;
        return shares;
    }

    private static void RefreshBatch(PendingBatch batch)
    {
        if (batch.IsTerminal)
        {
            batch.Diagnostic = batch.AnyObserved
                ? "Every action in the batch is authoritatively observed or explicitly rejected."
                : "Every action in the batch was explicitly rejected.";
        }
        else if (batch.AllActionsAccepted)
        {
            batch.Diagnostic = "Every action was accepted; producer/resource reservations remain until observation confirms execution.";
        }
        else if (batch.HasPartialResult)
        {
            batch.Diagnostic = batch.ActionsByProducer.Values.Any(action =>
                    action.Result == ProductionActionResultDisposition.Rejected)
                ? "Partial batch outcome: rejected producers were released; accepted/unknown work remains reserved."
                : "Some actions were accepted; unresolved producers/resources remain reserved pending results or observation.";
        }
        else
        {
            batch.Diagnostic = "Awaiting correlated action results; unknown acceptance retains all reservations.";
        }
    }

    private static ProductionActionBatchSnapshot CreateSnapshot(PendingBatch batch) =>
        new(
            batch.StepId,
            batch.ModeId,
            StatusFromState(batch.Handle.CurrentState),
            Array.AsReadOnly(batch.ActionsByProducer.OrderBy(pair => pair.Key)
                .Select(pair => new ProductionActionItemSnapshot(
                    pair.Key, pair.Value.Result, pair.Value.Observed)).ToArray()),
            batch.ReservedMinerals,
            batch.ReservedVespene,
            batch.ReservedFood,
            batch.Diagnostic);

    private static ProductionActionBatchStatus StatusFromState(string state) => state switch
    {
        Reserved => ProductionActionBatchStatus.Reserved,
        Submitted => ProductionActionBatchStatus.Submitted,
        PartiallyResolved => ProductionActionBatchStatus.PartiallyResolved,
        AwaitingObservation => ProductionActionBatchStatus.AwaitingObservation,
        Observed => ProductionActionBatchStatus.Observed,
        Rejected => ProductionActionBatchStatus.Rejected,
        _ => throw new InvalidOperationException($"Unknown production batch FSM state '{state}'.")
    };

    private static void RegisterDefinition()
    {
        lock (DefinitionSync)
        {
            if (_definitionRegistered) return;
            BotFsmApi.Create.CreateProcessingGroup(UnitBehaviorCatalog.ProductionProcessingGroup);
            BotFsmApi.Create.CreateFiniteStateMachine(FsmName, processRate: -1, processingGroup: UnitBehaviorCatalog.ProductionProcessingGroup)
                .State(Reserved)
                .State(Submitted)
                .State(PartiallyResolved)
                .State(AwaitingObservation)
                .State(Observed, onEnter: context =>
                {
                    var batch = (PendingBatch)context;
                    batch.Owner.RetireBatch(batch);
                })
                .State(Rejected, onEnter: context =>
                {
                    var batch = (PendingBatch)context;
                    batch.Owner.RetireBatch(batch);
                })
                .WithInitialState(Reserved)
                .Transition(Reserved, Submitted, context => ((PendingBatch)context).SubmissionHandedOff)
                .Transition(Submitted, Observed, context => ((PendingBatch)context).IsTerminal && ((PendingBatch)context).AnyObserved)
                .Transition(Submitted, Rejected, context => ((PendingBatch)context).IsTerminal && !((PendingBatch)context).AnyObserved)
                .Transition(Submitted, AwaitingObservation, context => ((PendingBatch)context).AllActionsAccepted)
                .Transition(Submitted, PartiallyResolved, context => ((PendingBatch)context).HasPartialResult)
                .Transition(PartiallyResolved, Observed, context => ((PendingBatch)context).IsTerminal && ((PendingBatch)context).AnyObserved)
                .Transition(PartiallyResolved, Rejected, context => ((PendingBatch)context).IsTerminal && !((PendingBatch)context).AnyObserved)
                .Transition(PartiallyResolved, AwaitingObservation, context => ((PendingBatch)context).AllActionsAccepted)
                .Transition(AwaitingObservation, Observed, context => ((PendingBatch)context).IsTerminal && ((PendingBatch)context).AnyObserved)
                .BuildDefinition();
            _definitionRegistered = true;
        }
    }

    private void RetireBatch(PendingBatch batch)
    {
        if (!_active.TryGetValue(batch.StepId, out var active) || !ReferenceEquals(active, batch))
            return;
        var snapshot = CreateSnapshot(batch);
        _diagnostics.Single(entry => entry.References(batch)).Complete(snapshot);
        _producerReservations.Release(batch.StepId);
        _active.Remove(batch.StepId);
        batch.IsValid = false;
        BotFsmApi.Interaction.DestroyInstance(batch.Handle);
    }

    /// <summary>Destroys every active batch handle, releases its reservations, and clears diagnostics.</summary>
    public void Clear()
    {
        foreach (var batch in _active.Values.ToArray())
        {
            _producerReservations.Release(batch.StepId);
            batch.IsValid = false;
            BotFsmApi.Interaction.DestroyInstance(batch.Handle);
        }
        _active.Clear();
        _diagnostics.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Clear();
    }

    private bool Block(
        string stepId,
        string modeId,
        string reason,
        out Sc2RaceProductionTranslation translation,
        out string blockReason)
    {
        blockReason = string.IsNullOrWhiteSpace(reason)
            ? "Production intent was rejected without a diagnostic reason."
            : reason;
        translation = Sc2RaceProductionTranslation.Blocked(blockReason);
        _diagnostics.Add(new DiagnosticEntry(new ProductionActionBatchSnapshot(
            stepId ?? string.Empty,
            modeId ?? string.Empty,
            ProductionActionBatchStatus.Blocked,
            Array.Empty<ProductionActionItemSnapshot>(),
            0,
            0,
            0,
            blockReason)));
        return false;
    }

    private sealed class DiagnosticEntry
    {
        private PendingBatch? _activeBatch;
        private ProductionActionBatchSnapshot? _snapshot;

        public DiagnosticEntry(PendingBatch activeBatch) => _activeBatch = activeBatch;
        public DiagnosticEntry(ProductionActionBatchSnapshot snapshot) => _snapshot = snapshot;

        public bool References(PendingBatch batch) => ReferenceEquals(_activeBatch, batch);

        public ProductionActionBatchSnapshot CreateSnapshot() =>
            _activeBatch is not null ? ProductionActionCoordinator.CreateSnapshot(_activeBatch) :
            _snapshot ?? throw new InvalidOperationException("Diagnostic entry has no active batch or snapshot.");

        public void Complete(ProductionActionBatchSnapshot snapshot)
        {
            _snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
            _activeBatch = null;
        }
    }

    private sealed class PendingBatch : IStateContext
    {
        public PendingBatch(
            ProductionActionCoordinator owner,
            string stepId,
            string modeId,
            uint targetAbilityId,
            IReadOnlyList<SC2APIProtocol.Action> actions,
            IReadOnlyList<ulong> producerTags,
            IReadOnlyList<uint> mineralsByAction,
            IReadOnlyList<uint> vespeneByAction,
            IReadOnlyList<float> foodByAction,
            uint reservedMinerals,
            uint reservedVespene,
            float reservedFood)
        {
            Owner = owner;
            Name = $"ProductionBatch:{stepId}";
            StepId = stepId;
            ModeId = modeId;
            TargetAbilityId = targetAbilityId;
            Actions = Array.AsReadOnly(actions.ToArray());
            ActionsByProducer = producerTags.Select((tag, index) => (tag, index))
                .ToDictionary(
                    item => item.tag,
                    item => new PendingAction(
                        mineralsByAction[item.index],
                        vespeneByAction[item.index],
                        foodByAction[item.index]));
            ReservedMinerals = reservedMinerals;
            ReservedVespene = reservedVespene;
            ReservedFood = reservedFood;
            Diagnostic = "Validated and reserved; not yet handed to the host.";
        }

        public ProductionActionCoordinator Owner { get; }
        public string Name { get; set; }
        public bool IsValid { get; set; } = true;
        public bool SubmissionHandedOff { get; set; }
        public BotFsmHandle Handle { get; set; } = null!;
        public bool AnyObserved => ActionsByProducer.Values.Any(action => action.Observed);
        public bool AllActionsAccepted => ActionsByProducer.Count > 0 && ActionsByProducer.Values.All(action => action.Result == ProductionActionResultDisposition.Accepted);
        public bool HasPartialResult => ActionsByProducer.Values.Any(action => action.Result != ProductionActionResultDisposition.Unknown);
        public bool IsTerminal => ActionsByProducer.Count > 0 && ActionsByProducer.Values.All(action => action.Observed || action.Result == ProductionActionResultDisposition.Rejected);
        public string StepId { get; }
        public string ModeId { get; }
        public uint TargetAbilityId { get; }
        public IReadOnlyList<SC2APIProtocol.Action> Actions { get; }
        public Dictionary<ulong, PendingAction> ActionsByProducer { get; }
        public uint ReservedMinerals { get; set; }
        public uint ReservedVespene { get; set; }
        public float ReservedFood { get; set; }
        public string Diagnostic { get; set; }
    }

    private sealed class PendingAction
    {
        public PendingAction(uint reservedMinerals, uint reservedVespene, float reservedFood)
        {
            ReservedMinerals = reservedMinerals;
            ReservedVespene = reservedVespene;
            ReservedFood = reservedFood;
        }

        public uint ReservedMinerals { get; }
        public uint ReservedVespene { get; }
        public float ReservedFood { get; }
        public ProductionActionResultDisposition Result { get; set; }
        public bool Observed { get; set; }
    }
}
