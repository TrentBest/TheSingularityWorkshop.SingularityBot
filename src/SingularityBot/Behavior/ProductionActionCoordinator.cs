using SC2APIProtocol;
using SingularityBot.Observation;

namespace SingularityBot.Behavior;

public enum ProductionActionResultDisposition
{
    Unknown,
    Accepted,
    Rejected
}

public enum ProductionActionBatchStatus
{
    Reserved,
    Submitted,
    PartiallyResolved,
    AwaitingObservation,
    Observed,
    Rejected,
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
public sealed class ProductionActionCoordinator
{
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
        bool activeOpener,
        Func<UnitObservationFacts, bool>? hasPositivePowerEvidence,
        out Sc2RaceProductionTranslation translation,
        out string blockReason)
    {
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
        if (activeOpener)
            return Block(intent.StepId, modeId, "The active opener owns this mode; production-plan coordination is disabled until an explicit handoff.", out translation, out blockReason);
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
            !string.Equals(intent.Producer, profile.ProducerUnit, StringComparison.OrdinalIgnoreCase))
            return Block(intent.StepId, modeId, "Intent target/producer does not match the uniquely selected race profile.", out translation, out blockReason);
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
            intent.StepId,
            modeId,
            translation.Actions.ToArray(),
            translation.ProducerTags.ToArray(),
            AllocateShares(translation.ReservedMinerals, translation.Actions.Count),
            AllocateShares(translation.ReservedVespene, translation.Actions.Count),
            AllocateShares(translation.ReservedFood, translation.Actions.Count),
            translation.ReservedMinerals,
            translation.ReservedVespene,
            translation.ReservedFood);
        _active.Add(intent.StepId, batch);
        _diagnostics.Add(new DiagnosticEntry(batch));
        blockReason = string.Empty;
        return true;
    }

    /// <summary>Marks the prepared batch as handed to the host submission list.</summary>
    public bool MarkSubmitted(string stepId)
    {
        if (!_active.TryGetValue(stepId, out var batch) || batch.Status != ProductionActionBatchStatus.Reserved)
            return false;
        batch.Status = ProductionActionBatchStatus.Submitted;
        batch.Diagnostic = "Action batch handed to the host; awaiting correlated per-action results or observation.";
        return true;
    }

    /// <summary>
    /// Applies one correlated result. Unknown/missing results are deliberately
    /// non-resolving; accepted actions retain reservations until observed.
    /// </summary>
    public bool ResolveActionResult(
        string stepId,
        ulong producerTag,
        ProductionActionResultDisposition disposition)
    {
        if (!_active.TryGetValue(stepId, out var batch) ||
            batch.Status == ProductionActionBatchStatus.Reserved ||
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
    /// Reconciles authoritative observation evidence for one producer. The host
    /// calls this only after it has matched the observed order to the target ability.
    /// </summary>
    public bool ReconcileObservedProducerOrder(string stepId, ulong producerTag)
    {
        if (!_active.TryGetValue(stepId, out var batch) ||
            batch.Status == ProductionActionBatchStatus.Reserved ||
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

    private void RefreshBatch(PendingBatch batch)
    {
        var unresolved = batch.ActionsByProducer.Values.Where(action => !action.Observed &&
            action.Result != ProductionActionResultDisposition.Rejected).ToArray();
        if (unresolved.Length == 0)
        {
            var status = batch.ActionsByProducer.Values.Any(action => action.Observed)
                ? ProductionActionBatchStatus.Observed
                : ProductionActionBatchStatus.Rejected;
            batch.Status = status;
            batch.Diagnostic = status == ProductionActionBatchStatus.Observed
                ? "Every action in the batch is authoritatively observed or explicitly rejected."
                : "Every action in the batch was explicitly rejected.";
            _producerReservations.Release(batch.StepId);
            _diagnostics.Single(entry => entry.References(batch)).Complete(CreateSnapshot(batch));
            _active.Remove(batch.StepId);
            return;
        }

        var accepted = batch.ActionsByProducer.Values.Count(action =>
            action.Result == ProductionActionResultDisposition.Accepted);
        var rejected = batch.ActionsByProducer.Values.Count(action =>
            action.Result == ProductionActionResultDisposition.Rejected);
        batch.Status = accepted == batch.ActionsByProducer.Count && rejected == 0
            ? ProductionActionBatchStatus.AwaitingObservation
            : accepted > 0 || rejected > 0
                ? ProductionActionBatchStatus.PartiallyResolved
                : ProductionActionBatchStatus.Submitted;
        batch.Diagnostic = rejected > 0
            ? "Partial batch outcome: rejected producers were released; accepted/unknown work remains reserved."
            : accepted == batch.ActionsByProducer.Count
                ? "Every action was accepted; producer/resource reservations remain until observation confirms execution."
                : accepted > 0
                    ? "Some actions were accepted; unresolved producers/resources remain reserved pending results or observation."
                    : "Awaiting correlated action results; unknown acceptance retains all reservations.";
    }

    private static ProductionActionBatchSnapshot CreateSnapshot(PendingBatch batch) =>
        new(
            batch.StepId,
            batch.ModeId,
            batch.Status,
            Array.AsReadOnly(batch.ActionsByProducer.OrderBy(pair => pair.Key)
                .Select(pair => new ProductionActionItemSnapshot(
                    pair.Key, pair.Value.Result, pair.Value.Observed)).ToArray()),
            batch.ReservedMinerals,
            batch.ReservedVespene,
            batch.ReservedFood,
            batch.Diagnostic);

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

    private sealed class PendingBatch
    {
        public PendingBatch(
            string stepId,
            string modeId,
            IReadOnlyList<SC2APIProtocol.Action> actions,
            IReadOnlyList<ulong> producerTags,
            IReadOnlyList<uint> mineralsByAction,
            IReadOnlyList<uint> vespeneByAction,
            IReadOnlyList<float> foodByAction,
            uint reservedMinerals,
            uint reservedVespene,
            float reservedFood)
        {
            StepId = stepId;
            ModeId = modeId;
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

        public string StepId { get; }
        public string ModeId { get; }
        public IReadOnlyList<SC2APIProtocol.Action> Actions { get; }
        public Dictionary<ulong, PendingAction> ActionsByProducer { get; }
        public uint ReservedMinerals { get; set; }
        public uint ReservedVespene { get; set; }
        public float ReservedFood { get; set; }
        public ProductionActionBatchStatus Status { get; set; } = ProductionActionBatchStatus.Reserved;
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
