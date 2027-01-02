using SingularityBot.Observation;
using SingularityBot.Spatial;

namespace SingularityBot.Behavior;

/// <summary>
/// Match-local authority for own Zerg townhall and planned expansion placement cells.
/// Footprint radii come only from SC2 AbilityData and are rasterized against the
/// captured SC2 placement grid. Missing evidence fails closed.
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
        Sc2GameDataCatalog gameData,
        SpatialGridSnapshot placementGrid)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(gameData);
        _observedTownHalls.Clear();
        _hasUnresolvedOwnTownHall = false;

        foreach (var unit in observation.Units.Where(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible && unit.HasPosition &&
            !observation.DeadUnitTags.Contains(unit.Tag) && IsTownHall(unit.UnitKind)))
        {
            if (placementGrid is null ||
                !gameData.UnitsById.TryGetValue(unit.UnitTypeId, out var unitFacts) ||
                !gameData.TryGetAbility(unitFacts.AbilityId, out var buildAbility) ||
                !placementGrid.TryGetFootprintCellIndices(
                    new MapPoint(unit.PositionX, unit.PositionY),
                    buildAbility.FootprintRadius, out var footprintCells))
            {
                _hasUnresolvedOwnTownHall = true;
                continue;
            }

            _observedTownHalls[unit.Tag] = new Reservation(footprintCells);
        }
    }

    /// <summary>
    /// Reserves the exact SC2-approved expansion center while it is planned or
    /// under construction. Pass null only after the plan is cancelled or observed.
    /// </summary>
    public void SetPendingExpansion(
        MapPoint? approvedCenter,
        Sc2AbilityFacts? hatcheryBuildAbility,
        SpatialGridSnapshot placementGrid)
    {
        if (approvedCenter is null)
        {
            _pendingExpansion = null;
            _hasUnresolvedPendingExpansion = false;
            return;
        }

        if (hatcheryBuildAbility is null || placementGrid is null ||
            !placementGrid.TryGetFootprintCellIndices(
                approvedCenter.Value, hatcheryBuildAbility.FootprintRadius,
                out var footprintCells))
        {
            _pendingExpansion = null;
            _hasUnresolvedPendingExpansion = true;
            return;
        }

        _hasUnresolvedPendingExpansion = false;
        _pendingExpansion = new Reservation(footprintCells);
    }

    /// <summary>
    /// Rejects tumor candidates whose rasterized SC2 footprint cells intersect
    /// an observed townhall or a still-pending own expansion reservation.
    /// SC2 placement queries remain the final legality check.
    /// </summary>
    public bool CanPlaceOwnCreepTumor(
        MapPoint proposedCenter,
        Sc2AbilityFacts tumorBuildAbility,
        SpatialGridSnapshot placementGrid,
        out string blockReason)
    {
        ArgumentNullException.ThrowIfNull(tumorBuildAbility);
        if (placementGrid is null)
        {
            blockReason = "PlacementGridUnavailable";
            return false;
        }
        if (!placementGrid.TryGetFootprintCellIndices(
            proposedCenter, tumorBuildAbility.FootprintRadius, out var tumorCells))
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

        foreach (var reservation in _observedTownHalls.Values)
        {
            if (reservation.Overlaps(tumorCells))
            {
                blockReason = "OwnTownHallFootprint";
                return false;
            }
        }

        if (_pendingExpansion is not null && _pendingExpansion.Overlaps(tumorCells))
        {
            blockReason = "OwnExpansionReservation";
            return false;
        }

        blockReason = string.Empty;
        return true;
    }

    private static bool IsTownHall(string kind) =>
        kind.Equals("Hatchery", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Lair", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Hive", StringComparison.OrdinalIgnoreCase);

    private sealed class Reservation
    {
        private readonly HashSet<int> _cells;
        public Reservation(IEnumerable<int> cells) => _cells = cells.ToHashSet();
        public bool Overlaps(IEnumerable<int> otherCells) => _cells.Overlaps(otherCells);
    }
}
