using SC2APIProtocol;
using SingularityBot.Observation;

namespace SingularityBot.Behavior;

/// <summary>
/// Bridges coordinator-prepared producer actions to the host's actual SC2
/// submission list. It retains exact action identity plus stable step/producer
/// identity so result order, missing results, and later observation evidence
/// cannot be guessed from array position.
/// </summary>
public sealed class ProductionActionSubmissionRouter
{
    private readonly Dictionary<(string StepId, ulong ProducerTag), Route> _routes = new();

    public int PendingRouteCount => _routes.Count;

    /// <summary>
    /// Registers a complete translated batch atomically. Each action must contain
    /// exactly the producer tag paired with it by the translator.
    /// </summary>
    public bool RegisterPreparedBatch(string stepId, Sc2RaceProductionTranslation translation)
    {
        if (string.IsNullOrWhiteSpace(stepId) || translation is null ||
            translation.IsBlocked || translation.Actions.Count == 0 ||
            translation.Actions.Count != translation.ProducerTags.Count ||
            translation.ProducerTags.Distinct().Count() != translation.ProducerTags.Count ||
            _routes.Keys.Any(key => string.Equals(key.StepId, stepId, StringComparison.Ordinal)))
            return false;

        var pending = new List<Route>(translation.Actions.Count);
        var actionReferences = new HashSet<SC2APIProtocol.Action>(ReferenceEqualityComparer.Instance);
        for (var index = 0; index < translation.Actions.Count; index++)
        {
            var action = translation.Actions[index];
            var producerTag = translation.ProducerTags[index];
            var command = action?.ActionRaw?.UnitCommand;
            if (action is null || command is null || command.AbilityId <= 0 ||
                command.UnitTags.Count != 1 || command.UnitTags[0] != producerTag ||
                producerTag == 0 || !actionReferences.Add(action) ||
                _routes.ContainsKey((stepId, producerTag)))
                return false;

            pending.Add(new Route(stepId, producerTag, checked((uint)command.AbilityId), action));
        }

        foreach (var route in pending)
            _routes.Add((route.StepId, route.ProducerTag), route);
        return true;
    }

    /// <summary>
    /// Transfers the prepared batch to the host only after every action has been
    /// placed in the outgoing frame list. The coordinator remains the FSM_API
    /// lifecycle authority.
    /// </summary>
    public bool MarkSubmitted(string stepId, ProductionActionCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        var routes = _routes.Values.Where(route =>
            string.Equals(route.StepId, stepId, StringComparison.Ordinal)).ToArray();
        if (routes.Length == 0 || routes.Any(route => route.Submitted) ||
            !coordinator.MarkSubmitted(stepId))
            return false;

        foreach (var route in routes)
            route.Submitted = true;
        return true;
    }

    /// <summary>
    /// Routes only results that can be uniquely correlated to an exact submitted
    /// action. Missing/short result arrays leave those producers unresolved.
    /// </summary>
    public int ResolveActionResults(
        IReadOnlyList<SC2APIProtocol.Action>? submittedActions,
        ResponseAction? response,
        ProductionActionCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        if (submittedActions is null || response?.Result is not { Count: > 0 })
            return 0;

        var resolved = 0;
        foreach (var route in _routes.Values
                     .Where(route => route.Submitted && !route.ResultRouted)
                     .ToArray())
        {
            var index = Sc2SubmittedActionCorrelator.FindSubmittedActionIndex(
                submittedActions, route.Action);
            if (index < 0 || index >= response.Result.Count)
                continue;

            var disposition = response.Result[index] == ActionResult.Success
                ? ProductionActionResultDisposition.Accepted
                : ProductionActionResultDisposition.Rejected;
            if (!coordinator.ResolveActionResult(route.StepId, route.ProducerTag, disposition))
                continue;

            route.ResultRouted = true;
            resolved++;
            if (disposition == ProductionActionResultDisposition.Rejected)
                _routes.Remove((route.StepId, route.ProducerTag));
        }

        return resolved;
    }

    /// <summary>
    /// Reconciles a producer only when the current normalized observation proves
    /// that the same live friendly producer has an order for its prepared ability.
    /// This path also resolves an action whose result was missing.
    /// </summary>
    public bool ReconcileObservedProducerOrder(
        string stepId,
        ulong producerTag,
        NormalizedObservation observation,
        ProductionActionCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(coordinator);
        if (!_routes.TryGetValue((stepId, producerTag), out var route) || !route.Submitted)
            return false;

        var producer = observation.Units.FirstOrDefault(unit =>
            unit.Tag == producerTag &&
            unit.Alliance == UnitAlliance.Self &&
            unit.IsLiveVisible &&
            !observation.DeadUnitTags.Contains(unit.Tag));
        if (producer is null || !producer.Orders.Any(order => order.AbilityId == route.TargetAbilityId))
            return false;

        if (!coordinator.ReconcileObservedProducerOrder(
                stepId, producerTag, route.TargetAbilityId))
            return false;

        _routes.Remove((stepId, producerTag));
        return true;
    }

    /// <summary>Reconciles every retained route against one authoritative observation.</summary>
    public int ReconcileObservedOrders(
        NormalizedObservation observation,
        ProductionActionCoordinator coordinator)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(coordinator);
        var resolved = 0;
        foreach (var route in _routes.Values.ToArray())
        {
            if (ReconcileObservedProducerOrder(
                    route.StepId, route.ProducerTag, observation, coordinator))
                resolved++;
        }
        return resolved;
    }

    /// <summary>
    /// Removes only one prepared batch's routes before submission. Once any
    /// route has been marked submitted, the batch is immutable and cannot be
    /// unregistered through this rollback path.
    /// </summary>
    public bool UnregisterPreparedBatch(string stepId)
    {
        if (string.IsNullOrWhiteSpace(stepId))
            return false;

        var routes = _routes.Values.Where(route =>
            string.Equals(route.StepId, stepId, StringComparison.Ordinal)).ToArray();
        if (routes.Length == 0 || routes.Any(route => route.Submitted))
            return false;

        foreach (var route in routes)
            _routes.Remove((route.StepId, route.ProducerTag));
        return true;
    }

    public void Clear() => _routes.Clear();

    private sealed class Route(
        string stepId,
        ulong producerTag,
        uint targetAbilityId,
        SC2APIProtocol.Action action)
    {
        public string StepId { get; } = stepId;
        public ulong ProducerTag { get; } = producerTag;
        public uint TargetAbilityId { get; } = targetAbilityId;
        public SC2APIProtocol.Action Action { get; } = action;
        public bool Submitted { get; set; }
        public bool ResultRouted { get; set; }
    }
}
