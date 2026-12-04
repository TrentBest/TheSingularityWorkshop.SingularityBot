using SingularityBot.Observation;

namespace SingularityBot.Behavior;

/// <summary>
/// Compiles the small, role-neutral mobile FSM movement subset into validated
/// SC2 atoms. Workers and Marines retain their existing command authorities.
/// </summary>
public static class Sc2MobileFsmActionTranslator
{
    public static IReadOnlyList<SC2APIProtocol.Action> Translate(
        IReadOnlyList<KeyValuePair<ulong, BehaviorCommand>> intents,
        IReadOnlyCollection<UnitBehaviorContext> contexts,
        NormalizedObservation observation,
        Sc2GameDataCatalog gameData,
        IReadOnlySet<ulong>? alreadyCommandedUnitTags = null)
    {
        ArgumentNullException.ThrowIfNull(intents);
        ArgumentNullException.ThrowIfNull(contexts);
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(gameData);
        var contextByTag = contexts.ToDictionary(context => context.UnitTag);
        var detailed = intents.Select(intent =>
        {
            contextByTag.TryGetValue(intent.Key, out var context);
            var targetTag = intent.Value switch
            {
                BehaviorCommand.FollowTarget => context?.FollowTargetTag,
                BehaviorCommand.MoveTowardsTarget => context?.MoveTowardsTargetTag,
                _ => null
            };
            return new BehaviorIntent(intent.Key, intent.Value, targetTag);
        }).ToArray();
        return Translate(detailed, contexts, observation, gameData, alreadyCommandedUnitTags);
    }

    /// <summary>
    /// Translates the winning typed intents without discarding their authoritative
    /// target/destination facts at the FSM-to-protocol boundary.
    /// </summary>
    public static IReadOnlyList<SC2APIProtocol.Action> Translate(
        IReadOnlyList<BehaviorIntent> intents,
        IReadOnlyCollection<UnitBehaviorContext> contexts,
        NormalizedObservation observation,
        Sc2GameDataCatalog gameData,
        IReadOnlySet<ulong>? alreadyCommandedUnitTags = null)
    {
        ArgumentNullException.ThrowIfNull(intents);
        ArgumentNullException.ThrowIfNull(contexts);
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(gameData);

        var contextByTag = contexts.ToDictionary(context => context.UnitTag);
        var atomicIntents = new List<Sc2AtomicActionIntent>();
        var considered = new HashSet<ulong>();

        foreach (var intent in intents.OrderBy(item => item.UnitTag))
        {
            if (intent.UnitTag == 0 ||
                !considered.Add(intent.UnitTag) ||
                alreadyCommandedUnitTags?.Contains(intent.UnitTag) == true ||
                !contextByTag.TryGetValue(intent.UnitTag, out var context) ||
                !context.IsValid ||
                !context.IsCurrentlyVisible ||
                context.IsWorker ||
                context.UnitKind.Equals("Marine", StringComparison.OrdinalIgnoreCase))
                continue;

            if (intent.Command is BehaviorCommand.ScoutSector or BehaviorCommand.ContainSector or
                BehaviorCommand.MoveAwayFromTarget or BehaviorCommand.RetreatToSafety or
                BehaviorCommand.FlankLeftOfTarget or BehaviorCommand.FlankRightOfTarget)
            {
                // Tactical destinations must be supplied by the planner for
                // this frame. Never infer retreat/flank points from stale
                // target or sector context.
                if (intent.DestinationX is not float x ||
                    intent.DestinationY is not float y ||
                    !float.IsFinite(x) || !float.IsFinite(y))
                    continue;

                atomicIntents.Add(new Sc2AtomicActionIntent(
                    intent.UnitTag, Sc2AtomicActionKind.Move, TargetX: x, TargetY: y));
                continue;
            }

            if (intent.Command is not (BehaviorCommand.FollowTarget or BehaviorCommand.MoveTowardsTarget))
                continue;

            var targetTag = intent.TargetUnitTag;
            // Following or moving toward oneself is a malformed assignment, not
            // a useful no-op; reject it before it reaches the atomic adapter.
            if (targetTag is not ulong target || target == 0 || target == intent.UnitTag)
                continue;

            atomicIntents.Add(new Sc2AtomicActionIntent(
                intent.UnitTag, Sc2AtomicActionKind.MoveToUnit, TargetUnitTag: target));
        }

        return Sc2AtomicActionTranslator.Translate(
            atomicIntents, observation, Sc2AtomicAbilitySet.From(gameData));
    }
}
