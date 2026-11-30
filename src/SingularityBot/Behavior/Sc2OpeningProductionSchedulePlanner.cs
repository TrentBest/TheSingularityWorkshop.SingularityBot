namespace SingularityBot.Behavior;

/// <summary>
/// Pure, deterministic deadline gate for Command Center production during the
/// first Barracks-to-Orbital handoff. All scheduling values use SC2 game loops.
/// A training order is admitted only when its build duration plus the
/// configured handoff buffer ends strictly before the Barracks deadline.
/// </summary>
public static class Sc2OpeningProductionSchedulePlanner
{
    public static OpeningProductionScheduleDecision Evaluate(
        uint currentGameLoop,
        bool barracksCommitted,
        uint? barracksCompletionGameLoop,
        uint scvBuildGameLoops,
        uint handoffBufferGameLoops)
    {
        if (!barracksCommitted)
            return new(true, "barracks-not-committed", null);

        if (barracksCompletionGameLoop is not uint completionLoop)
            return new(false, "barracks-completion-loop-unavailable", null);

        if (scvBuildGameLoops == 0)
            return new(false, "scv-build-duration-unavailable", null);

        var requiredLoops = (ulong)scvBuildGameLoops + handoffBufferGameLoops;
        var finishLoop = (ulong)currentGameLoop + requiredLoops;
        uint? latestSafeStart = completionLoop > requiredLoops
            ? completionLoop - (uint)requiredLoops - 1u
            : null;
        var eligible = finishLoop < completionLoop;

        return eligible
            ? new(true, "scv-finishes-before-barracks-deadline", latestSafeStart)
            : new(false, $"scv-deadline-conflict:current={currentGameLoop};finish={finishLoop};barracks={completionLoop};required={requiredLoops}", latestSafeStart);
    }
}

public readonly record struct OpeningProductionScheduleDecision(
    bool IsEligible,
    string Reason,
    uint? LatestSafeStartGameLoop);
