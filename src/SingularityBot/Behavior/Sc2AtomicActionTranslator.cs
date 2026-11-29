#nullable enable

using SC2APIProtocol;
using SingularityBot.Observation;

namespace SingularityBot.Behavior;

/// <summary>Primitive SC2 raw-command operations. Composite behavior must compile down to these atoms.</summary>
public enum Sc2AtomicActionKind
{
    Move,
    MoveToUnit,
    AttackMove,
    AttackUnit,
    Patrol,
    Stop,
    HoldPosition,
    SmartTarget,
    RepairTarget,
    CastAtPosition,
    CastOnUnit,
    CastOnSelf
}

/// <summary>A single unit's requested primitive operation; ability IDs always come from match game data.</summary>
public sealed record Sc2AtomicActionIntent(
    ulong UnitTag,
    Sc2AtomicActionKind Kind,
    uint? AbilityId = null,
    float? TargetX = null,
    float? TargetY = null,
    ulong? TargetUnitTag = null,
    bool Queue = false);

/// <summary>
/// The lowest-level command adapter. It validates live ownership and target evidence,
/// then emits exactly one SC2 raw command. It contains no tactical policy.
/// </summary>
public static class Sc2AtomicActionTranslator
{
    public static IReadOnlyList<SC2APIProtocol.Action> Translate(
        IEnumerable<Sc2AtomicActionIntent> intents,
        NormalizedObservation observation,
        Sc2AtomicAbilitySet abilities)
    {
        ArgumentNullException.ThrowIfNull(intents);
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(abilities);

        var units = observation.Units
            .Where(unit => unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                unit.HasPosition && !observation.DeadUnitTags.Contains(unit.Tag))
            .GroupBy(unit => unit.Tag)
            .ToDictionary(group => group.Key, group => group.First());
        var targets = observation.Units
            .Where(unit => unit.IsLiveVisible && unit.HasPosition &&
                !observation.DeadUnitTags.Contains(unit.Tag))
            .GroupBy(unit => unit.Tag)
            .ToDictionary(group => group.Key, group => group.First());

        var actions = new List<SC2APIProtocol.Action>();
        var commanded = new HashSet<ulong>();
        foreach (var intent in intents)
        {
            if (intent is null || intent.UnitTag == 0 || !commanded.Add(intent.UnitTag) ||
                !units.ContainsKey(intent.UnitTag) ||
                !TryResolve(intent, abilities, out var abilityId, out var targetTag, out var targetPoint) ||
                abilityId == 0 || abilityId > int.MaxValue)
                continue;

            if (intent.Kind is Sc2AtomicActionKind.AttackUnit &&
                (!targets.TryGetValue(intent.TargetUnitTag ?? 0, out var attackTarget) ||
                 attackTarget.Alliance != UnitAlliance.Enemy))
                continue;

            if (intent.Kind is Sc2AtomicActionKind.RepairTarget &&
                (!targets.TryGetValue(intent.TargetUnitTag ?? 0, out var repairTarget) ||
                 repairTarget.Alliance != UnitAlliance.Self ||
                 repairTarget.BuildProgress >= 1f && repairTarget.Health >= repairTarget.HealthMax))
                continue;

            if ((intent.Kind is Sc2AtomicActionKind.SmartTarget or Sc2AtomicActionKind.CastOnUnit or
                    Sc2AtomicActionKind.MoveToUnit) &&
                !targets.ContainsKey(intent.TargetUnitTag ?? 0))
                continue;

            var command = new ActionRawUnitCommand
            {
                AbilityId = checked((int)abilityId),
                UnitTags = { intent.UnitTag },
                QueueCommand = intent.Queue
            };
            // TargetUnitTag and TargetWorldSpacePos share a protobuf oneof.
            // Assigning the absent alternative (even null) clears the selected target.
            if (targetTag is ulong tag)
                command.TargetUnitTag = tag;
            else if (targetPoint is not null)
                command.TargetWorldSpacePos = targetPoint;

            actions.Add(new SC2APIProtocol.Action
            {
                ActionRaw = new ActionRaw { UnitCommand = command }
            });
        }

        return actions;
    }

    private static bool TryResolve(
        Sc2AtomicActionIntent intent,
        Sc2AtomicAbilitySet abilities,
        out uint abilityId,
        out ulong? targetTag,
        out Point2D? targetPoint)
    {
        abilityId = 0;
        targetTag = null;
        targetPoint = null;

        switch (intent.Kind)
        {
            case Sc2AtomicActionKind.Move:
                abilityId = abilities.Move ?? 0;
                return HasPoint(intent, out targetPoint);
            case Sc2AtomicActionKind.MoveToUnit:
                abilityId = abilities.Move ?? 0;
                targetTag = intent.TargetUnitTag;
                return targetTag is > 0;
            case Sc2AtomicActionKind.AttackMove:
                abilityId = abilities.Attack ?? 0;
                return HasPoint(intent, out targetPoint);
            case Sc2AtomicActionKind.AttackUnit:
                abilityId = abilities.Attack ?? 0;
                targetTag = intent.TargetUnitTag;
                return targetTag is > 0;
            case Sc2AtomicActionKind.Patrol:
                abilityId = abilities.Patrol ?? 0;
                return HasPoint(intent, out targetPoint);
            case Sc2AtomicActionKind.Stop:
                abilityId = abilities.Stop ?? 0;
                return true;
            case Sc2AtomicActionKind.HoldPosition:
                abilityId = abilities.HoldPosition ?? 0;
                return true;
            case Sc2AtomicActionKind.SmartTarget:
                abilityId = abilities.Smart ?? 0;
                targetTag = intent.TargetUnitTag;
                return targetTag is > 0;
            case Sc2AtomicActionKind.RepairTarget:
                abilityId = abilities.Repair ?? 0;
                targetTag = intent.TargetUnitTag;
                return targetTag is > 0;
            case Sc2AtomicActionKind.CastAtPosition:
                abilityId = intent.AbilityId ?? 0;
                return IsKnownAbility(abilityId, abilities) && HasPoint(intent, out targetPoint);
            case Sc2AtomicActionKind.CastOnUnit:
                abilityId = intent.AbilityId ?? 0;
                targetTag = intent.TargetUnitTag;
                return IsKnownAbility(abilityId, abilities) && targetTag is > 0;
            case Sc2AtomicActionKind.CastOnSelf:
                abilityId = intent.AbilityId ?? 0;
                return IsKnownAbility(abilityId, abilities);
            default:
                return false;
        }
    }

    private static bool IsKnownAbility(uint abilityId, Sc2AtomicAbilitySet abilities) =>
        abilityId > 0 && abilities.KnownAbilityIds?.Contains(abilityId) == true;

    private static bool HasPoint(Sc2AtomicActionIntent intent, out Point2D? point)
    {
        if (intent.TargetX is float x && intent.TargetY is float y &&
            float.IsFinite(x) && float.IsFinite(y))
        {
            point = new Point2D { X = x, Y = y };
            return true;
        }

        point = null;
        return false;
    }
}

/// <summary>Only uniquely resolved, non-zero abilities are admitted to primitive actions.</summary>
public sealed record Sc2AtomicAbilitySet(
    uint? Move,
    uint? Attack,
    uint? Patrol,
    uint? Stop,
    uint? HoldPosition,
    uint? Smart,
    uint? Repair,
    IReadOnlySet<uint>? KnownAbilityIds = null)
{
    public static Sc2AtomicAbilitySet From(Sc2GameDataCatalog gameData)
    {
        ArgumentNullException.ThrowIfNull(gameData);
        return new Sc2AtomicAbilitySet(
            gameData.MoveAbilityId,
            gameData.AttackAbilityId,
            gameData.ResolveUniqueAbilityId("Patrol"),
            gameData.StopAbilityId,
            gameData.ResolveUniqueAbilityId("HoldPosition"),
            gameData.SmartAbilityId,
            gameData.ResolveUniqueAbilityId("Repair"),
            gameData.AbilitiesById.Keys.ToHashSet());
    }
}
