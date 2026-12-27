#nullable enable annotations

using SC2APIProtocol;
using SingularityBot.Observation;

namespace SingularityBot.Behavior;

/// <summary>
/// Race-owned Zerg economy production loop. It borrows the Terran production
/// controller's evidence discipline: one order at a time, live resource/supply
/// validation, and no retry until an Egg/unit observation or rejection settles
/// the previous submission.
/// </summary>
public sealed class ZergEconomyProductionController
{
    public const int DronesPerCompletedBase = 18;
    public const int StrategicDroneTarget = 30;
    public const float OverlordSupplyReserve = 4f;

    private readonly Sc2UnitFacts _drone;
    private readonly Sc2UnitFacts _overlord;
    private readonly Sc2UnitFacts _queen;
    private readonly Sc2UnitFacts _larva;
    private readonly Sc2RaceProductionProfile _droneProfile;
    private readonly Sc2RaceProductionProfile _overlordProfile;
    private Sc2RaceProductionProfile? _pendingProfile;
    private Sc2UnitFacts? _pendingTarget;
    private int _pendingCompletedBaseline;
    private bool _awaitingObservation;

    public bool HasPendingAction => _pendingProfile is not null;
    public string LastDecision { get; private set; } = "idle";

    public ZergEconomyProductionController(
        Sc2UnitFacts drone,
        Sc2UnitFacts overlord,
        Sc2UnitFacts queen,
        Sc2UnitFacts larva)
    {
        _drone = drone ?? throw new ArgumentNullException(nameof(drone));
        _overlord = overlord ?? throw new ArgumentNullException(nameof(overlord));
        _queen = queen ?? throw new ArgumentNullException(nameof(queen));
        _larva = larva ?? throw new ArgumentNullException(nameof(larva));
        if (_drone.AbilityId == 0 || _overlord.AbilityId == 0 || _queen.AbilityId == 0 ||
            _drone.MineralCost == 0 || _overlord.MineralCost == 0 || _queen.MineralCost == 0 ||
            !_queen.Name.Equals("Queen", StringComparison.OrdinalIgnoreCase) ||
            !_larva.Name.Equals("Larva", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Resolved Drone, Overlord, Queen and Larva game data is inconsistent.");

        _droneProfile = new Sc2RaceProductionProfile(
            "zerg.economy.drone.v1", Race.Zerg, "Drone", "Larva",
            Array.Empty<string>(), false,
            "Sustain the opening worker economy from available Larva.");

        _overlordProfile = new Sc2RaceProductionProfile(
            "zerg.economy.overlord.v1", Race.Zerg, "Overlord", "Larva",
            Array.Empty<string>(), false,
            "Restore supply before the next worker or Queen production order.");
    }

    public void Reset()
    {
        _pendingProfile = null;
        _pendingTarget = null;
        _pendingCompletedBaseline = 0;
        _awaitingObservation = false;
        LastDecision = "reset";
    }

    /// <summary>
    /// Produces one macro action: restore Overlord supply, grow workers while
    /// preserving the authoritative Queen mineral cost, then yield to Queen production.
    /// Worker demand scales with completed town halls rather than stopping at a
    /// fixed first-base cap.
    /// </summary>
    public SC2APIProtocol.Action? TryCreateAction(
        NormalizedObservation observation,
        int? desiredDroneCount = null,
        bool allowDroneProduction = true,
        bool reserveQueenMinerals = true)
    {
        ArgumentNullException.ThrowIfNull(observation);

        if (_pendingProfile is not null && _pendingTarget is not null)
        {
            var pendingProgress = Sc2RaceProductionProgressReconciler.Reconcile(
                _pendingProfile, _pendingTarget, observation);
            if (pendingProgress.InProgressOrders > 0 ||
                pendingProgress.CompletedUnits > _pendingCompletedBaseline)
            {
                LastDecision = _pendingProfile.TargetUnit + "-order-observed";
                ClearPending();
                return null;
            }

            LastDecision = _awaitingObservation
                ? "awaiting-" + _pendingProfile.TargetUnit + "-egg-or-unit"
                : "awaiting-" + _pendingProfile.TargetUnit + "-action-result";
            return null;
        }

        var overlordProgress = Sc2RaceProductionProgressReconciler.Reconcile(
            _overlordProfile, _overlord, observation);
        var supplyRemaining = observation.FoodCap >= observation.FoodUsed
            ? observation.FoodCap - observation.FoodUsed
            : 0f;
        if (observation.FoodCap < 200 && supplyRemaining < Math.Max(_drone.FoodRequired, OverlordSupplyReserve))
        {
            if (overlordProgress.InProgressOrders > 0)
            {
                LastDecision = "awaiting-overlord-supply";
                return null;
            }
            return Submit(
                _overlordProfile, _overlord, overlordProgress.CompletedUnits,
                observation, "Overlord-supply");
        }

        var droneProgress = Sc2RaceProductionProgressReconciler.Reconcile(
            _droneProfile, _drone, observation);
        var completedBases = observation.Units.Count(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            !observation.DeadUnitTags.Contains(unit.Tag) && unit.BuildProgress >= 1f &&
            (unit.UnitKind.Equals("Hatchery", StringComparison.OrdinalIgnoreCase) ||
             unit.UnitKind.Equals("Lair", StringComparison.OrdinalIgnoreCase) ||
             unit.UnitKind.Equals("Hive", StringComparison.OrdinalIgnoreCase)));
        // Keep the first-base worker milestone intact, then expand the global
        // economy target toward the current 30-Drone doctrine. This is a total
        // army-wide worker cap, not 30 workers per town hall.
        var baseDesiredDrones = Math.Min(
            StrategicDroneTarget,
            checked(DronesPerCompletedBase + Math.Max(0, completedBases - 1) * 12));
        var desiredDrones = desiredDroneCount is int requestedDroneCount
            ? Math.Max(0, requestedDroneCount)
            : baseDesiredDrones;
        if (droneProgress.AccountedUnits < desiredDrones)
        {
            if (!allowDroneProduction)
            {
                LastDecision = "yielding-worker-order-for-expansion-preposition";
                return null;
            }

            var droneAndQueenReserve = (ulong)_drone.MineralCost +
                (reserveQueenMinerals ? _queen.MineralCost : 0u);
            if ((ulong)observation.Minerals < droneAndQueenReserve)
            {
                LastDecision = reserveQueenMinerals
                    ? "preserving-queen-mineral-reserve"
                    : "awaiting-drone-minerals";
                return null;
            }

            return Submit(
                _droneProfile, _drone, droneProgress.CompletedUnits,
                observation, "Drone-economy");
        }

        LastDecision = "base-worker-target-reached";
        return null;
    }

    public void OnActionResult(ResponseAction? response)
    {
        if (_pendingProfile is null)
            return;
        if (response?.Result is not { Count: > 0 })
            return;

        if (response.Result[0] == ActionResult.Success)
        {
            _awaitingObservation = true;
            LastDecision = "accepted-" + _pendingProfile.TargetUnit + "-awaiting-observation";
            return;
        }

        LastDecision = "rejected-" + _pendingProfile.TargetUnit + ":" + response.Result[0];
        ClearPending();
    }

    private SC2APIProtocol.Action? Submit(
        Sc2RaceProductionProfile profile,
        Sc2UnitFacts target,
        int completedBaseline,
        NormalizedObservation observation,
        string decision)
    {
        var translation = Sc2RaceProductionActionTranslator.Translate(
            profile, target, _larva, observation, desiredRemainingUnits: 1);
        if (translation.IsBlocked)
        {
            LastDecision = decision + "-blocked:" + translation.BlockReason;
            return null;
        }

        _pendingProfile = profile;
        _pendingTarget = target;
        _pendingCompletedBaseline = completedBaseline;
        _awaitingObservation = false;
        LastDecision = decision + "-submitted";
        return translation.Actions[0];
    }

    private void ClearPending()
    {
        _pendingProfile = null;
        _pendingTarget = null;
        _pendingCompletedBaseline = 0;
        _awaitingObservation = false;
    }
}
