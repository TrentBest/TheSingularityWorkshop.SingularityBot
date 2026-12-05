#nullable enable annotations
using SC2APIProtocol;
using SingularityBot.Observation;

namespace SingularityBot.Behavior;

/// <summary>
/// Converts idle Command Centers into Orbitals and spends available Orbital
/// energy on MULEs. Ability identifiers and upgrade costs come only from
/// the match's ResponseData; unsupported metadata disables the action.
/// </summary>
public sealed class Sc2OrbitalSupportController
{
    private ulong? _pendingUnitTag;
    private uint _pendingAbilityId;
    private uint _pendingGameLoop;
    private float? _pendingEnergyAtSubmission;
    private uint _retryNotBeforeGameLoop;

    public string LastOrbitalUpgradeDecision { get; private set; } = "not-evaluated";

    /// <summary>
    /// Admits the mandatory morph only after the opening scheduler has reserved
    /// this exact starting Command Center and stopped submitting new SCV orders.
    /// This prevents SCV and Orbital commands competing for the same producer
    /// in one observation frame.
    /// </summary>
    public static bool IsUpgradeAdmitted(
        bool demandOutstanding,
        ulong? startingCommandCenterTag,
        ulong? reservedCommandCenterTag) =>
        demandOutstanding &&
        startingCommandCenterTag is ulong startingTag &&
        reservedCommandCenterTag == startingTag;

    /// <summary>
    /// Stops starting new SCV orders at the first completed-Barracks event.
    /// An already queued SCV order is allowed to finish; the Orbital controller
    /// waits for that order to clear before submitting the 150-mineral morph.
    /// </summary>
    public static bool ShouldDrainScvQueueForOrbital(
        bool firstBarracksCommitted,
        bool firstBarracksCompleted,
        bool townHallUpgradeReady,
        bool scvScheduleEligible) =>
        firstBarracksCommitted &&
        (firstBarracksCompleted || townHallUpgradeReady || !scvScheduleEligible);
    public string LastMuleDecision { get; private set; } = "not-evaluated";

    /// <summary>
    /// Legacy first-base reservation query retained for isolated controller callers.
    /// The match loop now reserves the exact Town Hall selected by TownHallUpgradeFsm.
    /// Do not wait until the 150-mineral threshold: doing so lets continuous SCV
    /// production spend each new 50-mineral increment and starve the morph forever.
    /// The reservation survives an existing SCV order so production cannot refill
    /// the queue when it completes before the morph can be issued.
    /// </summary>
    public ulong? GetCommandCenterReservedForUpgrade(
        NormalizedObservation observation,
        Sc2GameDataCatalog gameData)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(gameData);

        var townHalls = observation.Units
            .Where(unit => unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                !observation.DeadUnitTags.Contains(unit.Tag) &&
                (IsKind(unit, "CommandCenter") || IsKind(unit, "OrbitalCommand") ||
                 IsKind(unit, "PlanetaryFortress")))
            .OrderBy(unit => unit.Tag)
            .ToArray();
        // SC2 unit tags are stable and the starting town hall predates later
        // expansions. Keep the first-base upgrade target stable as the economy grows.
        var firstBaseTownHall = townHalls.FirstOrDefault();

        var orbitalTechReady =
            observation.Units.Any(unit => unit.Alliance == UnitAlliance.Self &&
                unit.IsLiveVisible && IsSupplyDepot(unit) && unit.BuildProgress >= 1f) &&
            observation.Units.Any(unit => unit.Alliance == UnitAlliance.Self &&
                unit.IsLiveVisible && IsKind(unit, "Barracks") && unit.BuildProgress >= 1f);

        var orbitalMorphAlreadyQueued = firstBaseTownHall is not null &&
            gameData.OrbitalUpgradeAbilityId is > 0 &&
            firstBaseTownHall.Orders.Any(order =>
                order.AbilityId == gameData.OrbitalUpgradeAbilityId.Value);

        // Release the mineral/producer reservation as soon as the morph order
        // is observed. The main loop can then reserve the first Refinery instead.
        if (firstBaseTownHall is null || !IsKind(firstBaseTownHall, "CommandCenter") ||
            !orbitalTechReady || gameData.OrbitalUpgradeMineralCost == 0 || orbitalMorphAlreadyQueued)
            return null;

        return firstBaseTownHall.Tag;
    }

    public SC2APIProtocol.Action TryCreateAction(
        NormalizedObservation observation,
        Sc2GameDataCatalog gameData,
        uint reservedMinerals = 0,
        bool allowOrbitalUpgrade = true,
        ulong? permittedCommandCenterTag = null,
        IReadOnlySet<ulong>? reservedOrbitalTags = null,
        uint reservedEnergyForScan = 0,
        bool allowMules = true)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(gameData);
        LastOrbitalUpgradeDecision = "not-evaluated";
        LastMuleDecision = "not-evaluated";

        if (observation.GameLoop < _retryNotBeforeGameLoop)
        {
            LastOrbitalUpgradeDecision = "retry-backoff-after-rejected-command";
            LastMuleDecision = "retry-backoff-after-rejected-command";
            return null;
        }

        var townHalls = observation.Units
            .Where(unit => unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                !observation.DeadUnitTags.Contains(unit.Tag) &&
                (IsKind(unit, "CommandCenter") || IsKind(unit, "OrbitalCommand") ||
                 IsKind(unit, "PlanetaryFortress")))
            .OrderBy(unit => unit.Tag)
            .ToArray();

        if (_pendingUnitTag is ulong pendingTag)
        {
            var pendingUnit = townHalls.FirstOrDefault(unit => unit.Tag == pendingTag);
            if (pendingUnit is null)
            {
                ClearPending();
            }
            else if (pendingUnit.Orders.Any(order => order.AbilityId == _pendingAbilityId) ||
                (_pendingAbilityId == gameData.OrbitalUpgradeAbilityId &&
                    IsKind(pendingUnit, "OrbitalCommand")) ||
                (_pendingAbilityId == gameData.MuleCallDownAbilityId &&
                    _pendingEnergyAtSubmission is float submittedEnergy &&
                    submittedEnergy >= 50f &&
                    pendingUnit.Energy <= submittedEnergy - 50f))
            {
                // Resolve immediately from authoritative state change: the
                // Command Center became an Orbital, or the MULE cost was spent.
                ClearPending();
            }
            else if (observation.GameLoop <= _pendingGameLoop + 8)
            {
                LastOrbitalUpgradeDecision = "awaiting-pending-order-observation";
                LastMuleDecision = "deferred-by-pending-command";
                return null;
            }
            else
            {
                ClearPending();
            }
        }

        // Orbital capability unlocks with the first completed Barracks. Upgrade
        // immediately when the Depot prerequisite and resource reservations permit;
        // waiting for a second Barracks delays the first energy/MULE utility.
        // The match loop supplies the exact Town Hall admitted by its Orbital
        // upgrade FSM. Without an explicit tag, retain first-base behavior for
        // direct controller callers and legacy tests.
        var firstBaseTownHall = permittedCommandCenterTag is ulong permittedTag
            ? townHalls.FirstOrDefault(unit => unit.Tag == permittedTag)
            : townHalls.FirstOrDefault();
        // A Command Center's persistent worker-rally order is not a production
        // queue and must not block its Orbital morph. Only an observed SCV-train
        // order makes the town hall busy for this transition. If SCV ability data
        // is unavailable, retain the conservative HasOrders guard.
        // Once SC2 reports the morph order, it remains authoritative even
        // after the local submission-retry window expires. Do not reissue the
        // upgrade every frame while the unit is still represented as a
        // CommandCenter during the transition.
        var orbitalUpgradeAlreadyQueued = firstBaseTownHall is not null &&
            gameData.OrbitalUpgradeAbilityId is > 0 &&
            firstBaseTownHall.Orders.Any(order =>
                order.AbilityId == gameData.OrbitalUpgradeAbilityId.Value);
        var hasScvTrainingOrder = gameData.ScvTrainAbilityId is > 0
            ? firstBaseTownHall?.Orders.Any(order => order.AbilityId == gameData.ScvTrainAbilityId.Value) == true
            : firstBaseTownHall?.HasOrders == true;

        var orbitalBlockReason = orbitalUpgradeAlreadyQueued ? "morph-order-observed" :
            !allowOrbitalUpgrade ? "upgrade-disabled-by-policy" :
            firstBaseTownHall is null ? permittedCommandCenterTag.HasValue
                ? "permitted-command-center-not-visible"
                : "command-center-not-found" :
            !IsKind(firstBaseTownHall, "CommandCenter") ? "starting-town-hall-not-command-center" :
            !observation.Units.Any(unit => unit.Alliance == UnitAlliance.Self &&
                unit.IsLiveVisible && IsSupplyDepot(unit) && unit.BuildProgress >= 1f)
                ? "completed-supply-depot-not-observed" :
            !observation.Units.Any(unit => unit.Alliance == UnitAlliance.Self &&
                unit.IsLiveVisible && IsKind(unit, "Barracks") && unit.BuildProgress >= 1f)
                ? "completed-barracks-not-observed" :
            gameData.OrbitalUpgradeAbilityId is not > 0 ? "orbital-ability-unavailable-or-ambiguous" :
            gameData.OrbitalUpgradeMineralCost == 0 ? "orbital-cost-unavailable" :
            hasScvTrainingOrder ? "scv-training-order-active" :
            observation.Minerals < gameData.OrbitalUpgradeMineralCost + reservedMinerals
                ? "insufficient-unreserved-minerals"
                : null;

        if (orbitalBlockReason is null)
        {
            LastOrbitalUpgradeDecision = "submitted";
            return Submit(firstBaseTownHall!.Tag, gameData.OrbitalUpgradeAbilityId!.Value,
                observation.GameLoop);
        }

        LastOrbitalUpgradeDecision = orbitalBlockReason;

        if (!allowMules)
        {
            LastMuleDecision = "mules-disabled-by-economy-policy";
            return null;
        }

        if (gameData.MuleCallDownAbilityId is not > 0)
        {
            LastMuleDecision = "mule-ability-unavailable-or-ambiguous";
            return null;
        }

        if (!gameData.TryGetAbility(gameData.MuleCallDownAbilityId.Value, out var muleAbility))
        {
            LastMuleDecision = "mule-ability-data-unavailable";
            return null;
        }

        if (!float.IsFinite(muleAbility.CastRange) || muleAbility.CastRange < 0 ||
            (muleAbility.CastRange == 0 &&
                muleAbility.Target != AbilityData.Types.Target.Unit &&
                muleAbility.Target != AbilityData.Types.Target.PointOrUnit))
        {
            LastMuleDecision = "mule-target-metadata-invalid";
            return null;
        }

        if (!observation.CapturedFields.HasFlag(ObservationFields.MineralContents))
        {
            LastMuleDecision = "mineral-contents-not-captured";
            return null;
        }

        var visibleMineralFields = observation.Units
            .Where(unit => unit.Alliance == UnitAlliance.Neutral && unit.IsLiveVisible &&
                unit.HasPosition && unit.UnitKind.StartsWith("MineralField", StringComparison.OrdinalIgnoreCase) &&
                !observation.DeadUnitTags.Contains(unit.Tag))
            .ToArray();
        if (visibleMineralFields.Length == 0)
        {
            LastMuleDecision = "no-visible-mineral-fields";
            return null;
        }

        // MULE energy is spent whenever an eligible live mineral patch exists.
        // Do not suppress a Call Down merely because another MULE already targets
        // the richest patch; the opening policy prioritizes using every 50 energy.
        var mineralFields = visibleMineralFields
            .Where(unit => unit.MineralContents > 0)
            .ToArray();
        if (mineralFields.Length == 0)
        {
            LastMuleDecision = "no-eligible-mineral-fields-depleted";
            return null;
        }

        var orbitals = townHalls
            .Where(unit => IsKind(unit, "OrbitalCommand"))
            .ToArray();
        if (orbitals.Length == 0)
        {
            LastMuleDecision = "no-orbital-command-observed";
            return null;
        }

        var energyReadyOrbitals = orbitals
            .Where(unit => unit.Energy >= 50u)
            .ToArray();
        if (energyReadyOrbitals.Length == 0)
        {
            LastMuleDecision = "orbital-energy-below-mule-cost";
            return null;
        }

        var scanAvailableOrbitals = energyReadyOrbitals
            .Where(unit => !(reservedOrbitalTags?.Contains(unit.Tag) ?? false))
            .ToArray();
        if (scanAvailableOrbitals.Length == 0)
        {
            LastMuleDecision = "orbital-reserved-for-scan";
            return null;
        }

        var energyAvailableOrbitals = scanAvailableOrbitals
            .Where(unit => unit.Energy >= 50u + reservedEnergyForScan)
            .ToArray();
        if (energyAvailableOrbitals.Length == 0)
        {
            LastMuleDecision = "orbital-energy-reserved-for-scan";
            return null;
        }

        var orbital = energyAvailableOrbitals
            .Where(unit => !unit.Orders.Any(order =>
                order.AbilityId == gameData.MuleCallDownAbilityId.Value))
            .OrderByDescending(unit => unit.Energy)
            .ThenBy(unit => unit.Tag)
            .FirstOrDefault();
        if (orbital is null)
        {
            LastMuleDecision = "mule-call-down-order-already-observed";
            return null;
        }

        // Some SC2 data responses encode vision-wide unit targeting with a
        // zero numeric cast range. Treat zero as unbounded only for abilities
        // that accept a unit target; otherwise fail closed. Apply a distance
        // filter whenever ResponseData supplies a positive range.
        var maximumRangeSquared = muleAbility.CastRange * muleAbility.CastRange;
        var mineral = mineralFields
            .Where(unit => muleAbility.CastRange == 0 ||
                DistanceSquared(orbital, unit) <= maximumRangeSquared)
            .OrderByDescending(unit => unit.MineralContents)
            .ThenBy(unit => DistanceSquared(orbital, unit))
            .ThenBy(unit => unit.Tag)
            .FirstOrDefault();
        if (mineral is null)
        {
            LastMuleDecision = "no-mineral-field-in-ability-range";
            return null;
        }

        LastMuleDecision = "submitted";
        return Submit(orbital.Tag, gameData.MuleCallDownAbilityId.Value,
            observation.GameLoop, mineral.Tag, orbital.Energy);
    }

    public void OnActionResult(ActionResult? result)
    {
        if (result is null || result != ActionResult.Success)
        {
            _retryNotBeforeGameLoop = _pendingGameLoop == uint.MaxValue
                ? uint.MaxValue
                : _pendingGameLoop + 1;
            ClearPending();
        }
    }

    private SC2APIProtocol.Action Submit(
        ulong unitTag,
        uint abilityId,
        uint gameLoop,
        ulong? targetTag = null,
        float? energyAtSubmission = null)
    {
        _pendingUnitTag = unitTag;
        _pendingAbilityId = abilityId;
        _pendingGameLoop = gameLoop;
        _pendingEnergyAtSubmission = energyAtSubmission;
        var command = new ActionRawUnitCommand
        {
            AbilityId = checked((int)abilityId),
            QueueCommand = false
        };
        command.UnitTags.Add(unitTag);
        if (targetTag is ulong target)
            command.TargetUnitTag = target;
        return new SC2APIProtocol.Action { ActionRaw = new ActionRaw { UnitCommand = command } };
    }

    private void ClearPending()
    {
        _pendingUnitTag = null;
        _pendingAbilityId = 0;
        _pendingGameLoop = 0;
        _pendingEnergyAtSubmission = null;
    }

    private static bool IsSupplyDepot(UnitObservationFacts unit) =>
        IsKind(unit, "SupplyDepot") || IsKind(unit, "SupplyDepotLowered");

    private static bool IsKind(UnitObservationFacts unit, string kind) =>
        unit.UnitKind.Equals(kind, StringComparison.OrdinalIgnoreCase);

    private static float DistanceSquared(UnitObservationFacts left, UnitObservationFacts right)
    {
        var dx = left.PositionX - right.PositionX;
        var dy = left.PositionY - right.PositionY;
        return dx * dx + dy * dy;
    }
}
