using SC2APIProtocol;
using SingularityBot.Observation;

namespace SingularityBot.Behavior;

/// <summary>
/// First Zerg creep-frontier slice. One Overlord at a time trails the visible
/// Zergling/Queen force, deploys creep while stationary, and withdraws toward a
/// completed base once its observed health falls to the configured threshold.
/// Ability IDs are supplied by the active match's ResponseData.
/// </summary>
public sealed class ZergOverlordCreepScreenController
{
    public const float RetreatHealthFraction = 0.25f;
    private const float ArrivalRadius = 2.5f;
    private const float BehindArmyDistance = 2.5f;

    private readonly uint _moveAbilityId;
    private readonly uint _generateCreepAbilityId;

    public ZergOverlordCreepScreenController(uint moveAbilityId, uint generateCreepAbilityId)
    {
        if (moveAbilityId == 0)
            throw new ArgumentOutOfRangeException(nameof(moveAbilityId));
        if (generateCreepAbilityId == 0)
            throw new ArgumentOutOfRangeException(nameof(generateCreepAbilityId));
        _moveAbilityId = moveAbilityId;
        _generateCreepAbilityId = generateCreepAbilityId;
    }

    public IReadOnlyList<SC2APIProtocol.Action> Advance(NormalizedObservation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        var friendlies = observation.Units
            .Where(unit => unit.Alliance == UnitAlliance.Self &&
                unit.IsLiveVisible && unit.HasPosition &&
                !observation.DeadUnitTags.Contains(unit.Tag))
            .ToArray();
        var overlords = friendlies
            .Where(unit => unit.UnitKind.Equals("Overlord", StringComparison.OrdinalIgnoreCase))
            .OrderBy(unit => unit.Tag)
            .ToArray();
        if (overlords.Length == 0 ||
            !friendlies.Any(unit => unit.BuildProgress >= 1f &&
                (unit.UnitKind.Equals("Lair", StringComparison.OrdinalIgnoreCase) ||
                 unit.UnitKind.Equals("Hive", StringComparison.OrdinalIgnoreCase))))
            return Array.Empty<SC2APIProtocol.Action>();

        var bases = friendlies.Where(unit => unit.BuildProgress >= 1f &&
            IsBase(unit.UnitKind)).ToArray();
        var army = friendlies.Where(IsFrontlineUnit).ToArray();
        var armyCenter = army.Length == 0 ? (X: (float?)null, Y: (float?)null) :
            (X: army.Average(unit => unit.PositionX), Y: army.Average(unit => unit.PositionY));

        foreach (var overlord in overlords)
        {
            var home = bases.OrderBy(baseUnit => DistanceSquared(overlord.PositionX,
                overlord.PositionY, baseUnit.PositionX, baseUnit.PositionY)).FirstOrDefault();

            if (overlord.HealthMax > 0 &&
                overlord.Health / overlord.HealthMax <= RetreatHealthFraction)
            {
                if (home is null || DistanceSquared(overlord.PositionX, overlord.PositionY,
                        home.PositionX, home.PositionY) <= ArrivalRadius * ArrivalRadius ||
                    HasMoveOrderNear(overlord, home.PositionX, home.PositionY))
                    continue;
                return new[] { Move(overlord.Tag, home.PositionX, home.PositionY) };
            }

            if (overlord.Orders.Any(order => order.AbilityId == _generateCreepAbilityId))
                continue;

            if (armyCenter.X is null || armyCenter.Y is null || home is null)
                continue;

            var dxHome = home.PositionX - armyCenter.X.Value;
            var dyHome = home.PositionY - armyCenter.Y.Value;
            var homeDistance = MathF.Sqrt(dxHome * dxHome + dyHome * dyHome);
            if (homeDistance < 0.01f)
                continue;

            // Keep the creep source behind the force rather than on its leading edge.
            var targetX = armyCenter.X.Value + dxHome / homeDistance * BehindArmyDistance;
            var targetY = armyCenter.Y.Value + dyHome / homeDistance * BehindArmyDistance;
            if (DistanceSquared(overlord.PositionX, overlord.PositionY, targetX, targetY) <=
                ArrivalRadius * ArrivalRadius)
                return new[] { CreateUnitCommand(overlord.Tag, _generateCreepAbilityId) };

            if (HasMoveOrderNear(overlord, targetX, targetY))
                continue;
            return new[] { Move(overlord.Tag, targetX, targetY) };
        }

        return Array.Empty<SC2APIProtocol.Action>();
    }

    private bool HasMoveOrderNear(UnitObservationFacts unit, float x, float y) =>
        unit.Orders.Any(order => order.AbilityId == _moveAbilityId &&
            order.TargetPositionX.HasValue && order.TargetPositionY.HasValue &&
            DistanceSquared(order.TargetPositionX.Value, order.TargetPositionY.Value, x, y) <= 9f);

    private SC2APIProtocol.Action Move(ulong tag, float x, float y) =>
        new()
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

    private static SC2APIProtocol.Action CreateUnitCommand(ulong tag, uint abilityId) =>
        new()
        {
            ActionRaw = new ActionRaw
            {
                UnitCommand = new ActionRawUnitCommand
                {
                    AbilityId = checked((int)abilityId),
                    UnitTags = { tag },
                    QueueCommand = false
                }
            }
        };

    private static bool IsFrontlineUnit(UnitObservationFacts unit) =>
        unit.UnitKind.Equals("Zergling", StringComparison.OrdinalIgnoreCase) ||
        unit.UnitKind.Equals("Queen", StringComparison.OrdinalIgnoreCase);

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
