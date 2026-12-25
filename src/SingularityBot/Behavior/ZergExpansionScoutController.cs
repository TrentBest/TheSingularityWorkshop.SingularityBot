using SC2APIProtocol;
using SingularityBot.Observation;
using SingularityBot.Spatial;

namespace SingularityBot.Behavior;

/// <summary>
/// Sends one healthy Overlord to the proposed Hatchery footprint behind the
/// nearest observed, unoccupied Zerg mineral line. This is a visual probe only.
/// </summary>
public sealed class ZergExpansionScoutController
{
    public const float RetreatHealthFraction = 0.25f;
    private const float ArrivalRadius = 2.5f;
    private readonly uint _moveAbilityId;

    public ZergExpansionScoutController(uint moveAbilityId)
    {
        if (moveAbilityId == 0)
            throw new ArgumentOutOfRangeException(nameof(moveAbilityId));
        _moveAbilityId = moveAbilityId;
    }

    public IReadOnlyList<SC2APIProtocol.Action> Advance(NormalizedObservation observation, SpatialMap spatialMap)
    {
        ArgumentNullException.ThrowIfNull(observation);
        // Without a resolved enemy start, the planner cannot prove that a
        // candidate is on our half of the map. Prefer no scout order to a guess.
        if (spatialMap?.Side is null)
            return Array.Empty<SC2APIProtocol.Action>();

        var friendlies = observation.Units
            .Where(unit => unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                unit.HasPosition && !observation.DeadUnitTags.Contains(unit.Tag))
            .ToArray();
        var overlord = friendlies
            .Where(unit => unit.UnitKind.Equals("Overlord", StringComparison.OrdinalIgnoreCase))
            .OrderBy(unit => unit.Tag).FirstOrDefault();
        if (overlord is null)
            return Array.Empty<SC2APIProtocol.Action>();

        var bases = friendlies
            .Where(unit => unit.BuildProgress >= 1f && IsBase(unit.UnitKind)).ToArray();
        var home = bases.OrderBy(baseUnit => DistanceSquared(overlord.PositionX, overlord.PositionY,
            baseUnit.PositionX, baseUnit.PositionY)).ThenBy(baseUnit => baseUnit.Tag).FirstOrDefault();

        if (overlord.HealthMax > 0 && overlord.Health / overlord.HealthMax <= RetreatHealthFraction)
        {
            if (home is null || DistanceSquared(overlord.PositionX, overlord.PositionY,
                home.PositionX, home.PositionY) <= ArrivalRadius * ArrivalRadius ||
                HasMoveOrderNear(overlord, home.PositionX, home.PositionY))
                return Array.Empty<SC2APIProtocol.Action>();
            return new[] { Move(overlord.Tag, home.PositionX, home.PositionY) };
        }

        if (bases.Length == 0)
            return Array.Empty<SC2APIProtocol.Action>();

        var candidates = ExpansionSitePlanner.FindTownHallCandidates(observation, spatialMap);
        if (candidates.Count == 0)
            return Array.Empty<SC2APIProtocol.Action>();
        var target = candidates[0];

        if (DistanceSquared(overlord.PositionX, overlord.PositionY, target.X, target.Y) <=
            ArrivalRadius * ArrivalRadius || HasMoveOrderNear(overlord, target.X, target.Y))
            return Array.Empty<SC2APIProtocol.Action>();

        Console.WriteLine($"[ZergExpansionScout] Overlord {overlord.Tag} moving to proposed natural Hatchery site ({target.X:F1},{target.Y:F1}).");
        return new[] { Move(overlord.Tag, target.X, target.Y) };
    }

    private bool HasMoveOrderNear(UnitObservationFacts unit, float x, float y) =>
        unit.Orders.Any(order => order.AbilityId == _moveAbilityId &&
            order.TargetPositionX.HasValue && order.TargetPositionY.HasValue &&
            DistanceSquared(order.TargetPositionX.Value, order.TargetPositionY.Value, x, y) <= 9f);

    private SC2APIProtocol.Action Move(ulong tag, float x, float y) => new()
    {
        ActionRaw = new ActionRaw
        {
            UnitCommand = new ActionRawUnitCommand
            {
                AbilityId = checked((int)_moveAbilityId),
                UnitTags = { tag },
                TargetWorldSpacePos = new Point2D { X = x, Y = y },
                QueueCommand = false
            }
        }
    };

    private static bool IsBase(string kind) =>
        kind.Equals("Hatchery", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Lair", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Hive", StringComparison.OrdinalIgnoreCase);

    private static float DistanceSquared(float x1, float y1, float x2, float y2)
    {
        var dx = x1 - x2;
        var dy = y1 - y2;
        return dx * dx + dy * dy;
    }
}
