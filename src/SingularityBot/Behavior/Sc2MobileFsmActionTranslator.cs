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
        var atomicIntents = new List<Sc2AtomicActionIntent>();
        var considered = new HashSet<ulong>();

        foreach (var intent in intents.OrderBy(item => item.Key))
        {
            if (intent.Key == 0 ||
                !considered.Add(intent.Key) ||
                alreadyCommandedUnitTags?.Contains(intent.Key) == true ||
                !contextByTag.TryGetValue(intent.Key, out var context) ||
                !context.IsValid ||
                !context.IsCurrentlyVisible ||
                context.IsWorker ||
                context.UnitKind.Equals("Marine", StringComparison.OrdinalIgnoreCase))
                continue;

            var targetTag = intent.Value switch
            {
                BehaviorCommand.FollowTarget => context.FollowTargetTag,
                BehaviorCommand.MoveTowardsTarget => context.MoveTowardsTargetTag,
                _ => null
            };

            // Following or moving toward oneself is a malformed assignment, not
            // a useful no-op; reject it before it reaches the atomic adapter.
            if (targetTag is not ulong target || target == 0 || target == intent.Key)
                continue;

            atomicIntents.Add(new Sc2AtomicActionIntent(
                intent.Key, Sc2AtomicActionKind.MoveToUnit, TargetUnitTag: target));
        }

        return Sc2AtomicActionTranslator.Translate(
            atomicIntents, observation, Sc2AtomicAbilitySet.From(gameData));
    }
}
