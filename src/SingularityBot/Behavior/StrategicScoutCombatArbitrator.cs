namespace SingularityBot.Behavior;

/// <summary>
/// Gives local combat precedence over a Marine's scouting movement without
/// returning that unit to legacy rally control. Threat presence is sufficient
/// to pause a scout even when the global focus-target planner elects to hold.
/// </summary>
public static class StrategicScoutCombatArbitrator
{
    public static IReadOnlySet<ulong> FindCombatOverrides(
        IReadOnlyList<StrategicJobDecision> scoutDecisions,
        IReadOnlyList<MarineTacticalDecision> combatPreview)
    {
        ArgumentNullException.ThrowIfNull(scoutDecisions);
        ArgumentNullException.ThrowIfNull(combatPreview);

        var acceptedScoutTags = scoutDecisions
            .Where(decision => decision.IsAccepted &&
                decision.Posting.Kind == StrategicJobKind.Scout &&
                decision.Reservation?.UnitTag is not null)
            .Select(decision => decision.Reservation!.UnitTag!.Value)
            .ToHashSet();

        return combatPreview
            .Where(decision => acceptedScoutTags.Contains(decision.MarineTag) &&
                (decision.ThreatDps > 0 || decision.Action != MarineTacticalAction.Hold))
            .Select(decision => decision.MarineTag)
            .ToHashSet();
    }
}
