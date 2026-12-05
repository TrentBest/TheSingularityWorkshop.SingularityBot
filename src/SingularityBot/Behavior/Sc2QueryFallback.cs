using SC2APIProtocol;
using SingularityBot.Observation;
using SingularityBot.Spatial;

namespace SingularityBot.Behavior;

/// <summary>
/// Bot-owned fallback for SC2 query operations when the immutable upstream
/// ladder adapter exposes only the original Bot lifecycle contract.
/// </summary>
internal static class Sc2QueryFallback
{
    public static ResponseQuery Resolve(
        RequestQuery request,
        Sc2GameDataCatalog gameData,
        SpatialTerrain terrain,
        NormalizedObservation observation)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(gameData);
        ArgumentNullException.ThrowIfNull(observation);

        var response = new ResponseQuery();

        // A zero pathing distance is deliberately treated as "unknown" by the
        // worker planner, which then uses its geometric-distance fallback.
        foreach (var _ in request.Pathing)
            response.Pathing.Add(new ResponseQueryPathing { Distance = 0 });

        // The base Bot contract cannot issue per-unit ability queries. Returning
        // an empty ability set safely disables optional abilities such as spray.
        foreach (var abilityQuery in request.Abilities)
            response.Abilities.Add(new ResponseQueryAvailableAbilities
            {
                UnitTag = abilityQuery.UnitTag
            });

        foreach (var placement in request.Placements)
        {
            var result = IsPlacementValid(placement, gameData, terrain, observation)
                ? ActionResult.Success
                : ActionResult.CantBuildLocationInvalid;
            response.Placements.Add(new ResponseQueryBuildingPlacement { Result = result });
        }

        return response;
    }

    private static bool IsPlacementValid(
        RequestQueryBuildingPlacement placement,
        Sc2GameDataCatalog gameData,
        SpatialTerrain terrain,
        NormalizedObservation observation)
    {
        if (placement.TargetPos is null || placement.AbilityId <= 0 ||
            !gameData.TryGetAbility((uint)placement.AbilityId, out var ability) ||
            !float.IsFinite(ability.FootprintRadius) || ability.FootprintRadius <= 0)
            return false;

        if (!float.IsFinite(placement.TargetPos.X) || !float.IsFinite(placement.TargetPos.Y))
            return false;

        var target = new MapPoint(placement.TargetPos.X, placement.TargetPos.Y);

        // Refinery placement is the one unit-targeted Terran structure: the
        // target is the neutral geyser itself, which is intentionally occupied.
        if (ability.Target == AbilityData.Types.Target.Unit)
        {
            return ability.ButtonName.Contains("Refinery", StringComparison.OrdinalIgnoreCase) &&
                IsAvailableGeyser(target, ability.FootprintRadius, observation);
        }

        if (terrain is null ||
            !terrain.TryIsBuildable(target, ability.FootprintRadius, out var buildable) ||
            !buildable)
            return false;

        var footprintRadius = ability.FootprintRadius;
        foreach (var unit in observation.Units)
        {
            if (unit.Tag == placement.PlacingUnitTag ||
                !unit.IsLiveVisible ||
                !unit.HasPosition ||
                !float.IsFinite(unit.PositionX) ||
                !float.IsFinite(unit.PositionY) ||
                observation.DeadUnitTags.Contains(unit.Tag))
                continue;

            var dx = unit.PositionX - target.X;
            var dy = unit.PositionY - target.Y;
            var unitRadius = float.IsFinite(unit.CollisionRadius)
                ? Math.Max(0, unit.CollisionRadius)
                : 0;
            var combinedRadius = footprintRadius + unitRadius;
            var combinedRadiusSquared = combinedRadius * combinedRadius;
            if ((dx * dx) + (dy * dy) < combinedRadiusSquared)
                return false;
        }

        return true;
    }

    private static bool IsAvailableGeyser(
        MapPoint target,
        float footprintRadius,
        NormalizedObservation observation)
    {
        var geyser = observation.Units
            .Where(unit => unit.Alliance == UnitAlliance.Neutral &&
                unit.IsLiveVisible && unit.HasPosition &&
                float.IsFinite(unit.PositionX) && float.IsFinite(unit.PositionY) &&
                !observation.DeadUnitTags.Contains(unit.Tag) &&
                unit.UnitKind.Contains("Geyser", StringComparison.OrdinalIgnoreCase))
            .OrderBy(unit =>
            {
                var dx = unit.PositionX - target.X;
                var dy = unit.PositionY - target.Y;
                return (dx * dx) + (dy * dy);
            })
            .FirstOrDefault();

        if (geyser is null)
            return false;

        var geyserDx = geyser.PositionX - target.X;
        var geyserDy = geyser.PositionY - target.Y;
        if ((geyserDx * geyserDx) + (geyserDy * geyserDy) > 0.5f)
            return false;

        return !observation.Units.Any(unit =>
            unit.IsLiveVisible &&
            unit.HasPosition &&
            float.IsFinite(unit.PositionX) && float.IsFinite(unit.PositionY) &&
            !observation.DeadUnitTags.Contains(unit.Tag) &&
            (unit.UnitKind.Contains("Refinery", StringComparison.OrdinalIgnoreCase) ||
             unit.UnitKind.Contains("Assimilator", StringComparison.OrdinalIgnoreCase) ||
             unit.UnitKind.Contains("Extractor", StringComparison.OrdinalIgnoreCase)) &&
            float.IsFinite(unit.PositionX) && float.IsFinite(unit.PositionY) &&
            DistanceSquared(unit.PositionX, unit.PositionY, target.X, target.Y) <
                MathF.Pow(footprintRadius + (float.IsFinite(unit.CollisionRadius)
                    ? Math.Max(0, unit.CollisionRadius)
                    : 0), 2));
    }

    private static float DistanceSquared(float x1, float y1, float x2, float y2)
    {
        var dx = x1 - x2;
        var dy = y1 - y2;
        return (dx * dx) + (dy * dy);
    }
}
