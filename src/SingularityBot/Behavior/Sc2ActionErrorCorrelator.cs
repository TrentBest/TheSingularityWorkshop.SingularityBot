using SC2APIProtocol;

namespace SingularityBot.Behavior;

/// <summary>
/// Correlates observation-level SC2 action errors with actions submitted in the
/// preceding frame when the host does not provide per-action callbacks.
/// </summary>
internal static class Sc2ActionErrorCorrelator
{
    public static bool TryResolve(
        IList<(SC2APIProtocol.Action Action, System.Action<ActionResult?> Resolve)> routes,
        ulong unitTag,
        ulong abilityId,
        ActionResult result)
    {
        ArgumentNullException.ThrowIfNull(routes);

        for (var index = 0; index < routes.Count; index++)
        {
            var route = routes[index];
            var command = route.Action?.ActionRaw?.UnitCommand;
            if (command is null ||
                unchecked((ulong)command.AbilityId) != abilityId ||
                !command.UnitTags.Contains(unitTag))
                continue;

            routes.RemoveAt(index);
            route.Resolve?.Invoke(result);
            return true;
        }

        return false;
    }
}
