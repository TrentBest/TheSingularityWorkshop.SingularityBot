using SC2APIProtocol;

namespace SingularityBot.Behavior;

/// <summary>
/// Maps a host-submitted SC2 action back to its per-action result. Prefer
/// reference identity; transports that copy actions may use the complete
/// unit-command identity as a deterministic fallback. Ambiguous copied-command
/// matches fail closed instead of assigning one result to multiple actions.
/// </summary>
internal static class Sc2SubmittedActionCorrelator
{
    public static int FindSubmittedActionIndex(
        IReadOnlyList<SC2APIProtocol.Action> submittedActions,
        SC2APIProtocol.Action expectedAction)
    {
        if (submittedActions is null || expectedAction is null)
            return -1;

        var referenceMatch = -1;
        for (var index = 0; index < submittedActions.Count; index++)
        {
            if (!ReferenceEquals(submittedActions[index], expectedAction))
                continue;

            // Even object identity is ambiguous if a host accidentally inserts
            // the same action instance more than once. Never route one result to
            // an arbitrary duplicate slot.
            if (referenceMatch >= 0)
                return -1;
            referenceMatch = index;
        }
        if (referenceMatch >= 0)
            return referenceMatch;

        var expected = expectedAction.ActionRaw?.UnitCommand;
        if (expected is null)
            return -1;

        var matchedIndex = -1;
        for (var index = 0; index < submittedActions.Count; index++)
        {
            var candidate = submittedActions[index]?.ActionRaw?.UnitCommand;
            if (candidate is null ||
                candidate.AbilityId != expected.AbilityId ||
                !candidate.UnitTags.SequenceEqual(expected.UnitTags) ||
                candidate.TargetCase != expected.TargetCase ||
                candidate.TargetUnitTag != expected.TargetUnitTag ||
                candidate.TargetWorldSpacePos?.X != expected.TargetWorldSpacePos?.X ||
                candidate.TargetWorldSpacePos?.Y != expected.TargetWorldSpacePos?.Y)
                continue;

            // A copied action can only be correlated by value when that value
            // identifies exactly one submitted action. Never guess between
            // duplicate commands: an incorrect result would corrupt ownership.
            if (matchedIndex >= 0)
                return -1;

            matchedIndex = index;
        }

        return matchedIndex;
    }
}
