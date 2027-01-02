using SingularityBot.Observation;
using SingularityBot.Spatial;

namespace SingularityBot.Behavior;

/// <summary>
/// Match-local authority for own Zerg townhall and planned expansion footprints.
/// Footprint radii come only from SC2 AbilityData; missing evidence fails closed.
/// </summary>
public sealed class ZergTownHallFootprintReservations
{
    private readonly Dictionary<ulong, Reservation> _observedTownHalls = new();
    private Reservation? _pendingExpansion;
    private bool _hasUnresolvedOwnTownHall;
    private bool _hasUnresolvedPendingExpansion;

    public bool HasAuthoritativeObservedFootprints =>
        !_hasUnresolvedOwnTownHall && _observedTownHalls.Count > 0;

    public IReadOnlyCollection<ulong> ObservedTownHallTags =>
        _observedTownHalls.Keys.OrderBy(tag => tag).ToArray();

    public void RefreshObservedTownHalls(
        NormalizedObservation observation,
        Sc2GameDataCatalog gameData)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(gameData);
        _observedTownHalls.Clear();
        _hasUnresolvedOwnTownHall = false;

        foreach (var unit in observation.Units.Where(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible && unit.HasPosition &&
            !observation.DeadUnitTags.Contains(unit.Tag) && IsTownHall(unit.UnitKind)))
        {
            if (!gameData.UnitsById.TryGetValue(unit.UnitTypeId, out var unitFacts) ||
                !gameData.TryGetAbility(unitFacts.AbilityId, out var buildAbility) ||
                !float.IsFinite(buildAbility.FootprintRadius) || buildAbility.FootprintRadius <= 0)
            {
                _hasUnresolvedOwnTownHall = true;
                continue;
            }

            _observedTownHalls[unit.Tag] = new Reservation(
                new MapPoint(unit.PositionX, unit.PositionY),
                buildAbility.FootprintRadius);
        }
    }

    /// <summary>
    /// Reserves the exact SC2-approved expansion center while it is planned or
    /// under construction. Pass null only after the plan is cancelled or observed.
    /// </summary>
    public void SetPendingExpansion(MapPoint? approvedCenter, Sc2AbilityFacts? hatcheryBuildAbility)
    {
        if (approvedCenter is null)
        {
            _pendingExpansion = null;
            _hasUnresolvedPendingExpansion = false;
            return;
        }

        if (hatcheryBuildAbility is null ||
            !float.IsFinite(hatcheryBuildAbility.FootprintRadius) ||
            hatcheryBuildAbility.FootprintRadius <= 0)
        {
            _pendingExpansion = null;
            _hasUnresolvedPendingExpansion = true;
            return;
        }

        _hasUnresolvedPendingExpansion = false;
        _pendingExpansion = new Reservation(
            approvedCenter.Value, hatcheryBuildAbility.FootprintRadius);
    }

    /// <summary>
    /// Checks conservative footprint overlap using SC2-reported placement radii.
    /// This is a geometric reservation guard; SC2 placement query remains final authority.
    /// </summary>
    public bool CanPlaceOwnCreepTumor(
        MapPoint proposedCenter,
        Sc2AbilityFacts tumorBuildAbility,
        out string blockReason)
    {
        ArgumentNullException.ThrowIfNull(tumorBuildAbility);
        if (!float.IsFinite(tumorBuildAbility.FootprintRadius) ||
            tumorBuildAbility.FootprintRadius <= 0)
        {
            blockReason = "TumorFootprintUnknown";
            return false;
        }

        if (_hasUnresolvedOwnTownHall)
        {
            blockReason = "OwnTownHallFootprintUnresolved";
            return false;
        }
        if (_hasUnresolvedPendingExpansion)
        {
            blockReason = "OwnExpansionReservationUnresolved";
            return false;
        }

        var tumorRadius = tumorBuildAbility.FootprintRadius;
        foreach (var reservation in _observedTownHalls.Values)
        {
            if (Overlaps(proposedCenter, tumorRadius, reservation))
            {
                blockReason = "OwnTownHallFootprint";
                return false;
            }
        }

        if (_pendingExpansion is Reservation expansion &&
            Overlaps(proposedCenter, tumorRadius, expansion))
        {
            blockReason = "OwnExpansionReservation";
            return false;
        }

        blockReason = string.Empty;
        return true;
    }

    private static bool Overlaps(MapPoint center, float radius, Reservation reservation)
    {
        var combinedRadius = radius + reservation.FootprintRadius;
        return center.DistanceSquaredTo(reservation.Center) <= combinedRadius * combinedRadius;
    }

    private static bool IsTownHall(string kind) =>
        kind.Equals("Hatchery", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Lair", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Hive", StringComparison.OrdinalIgnoreCase);

    private sealed record Reservation(MapPoint Center, float FootprintRadius);
}
