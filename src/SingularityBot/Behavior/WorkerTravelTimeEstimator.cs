#nullable enable

using SingularityBot.Observation;

namespace SingularityBot.Behavior;

/// <summary>Estimated worker arrival based on observed position and authoritative unit movement speed.</summary>
public sealed record WorkerArrivalEstimate(
    ulong WorkerTag,
    float TravelDistance,
    float TravelSeconds,
    uint TravelGameLoops,
    uint EstimatedArrivalGameLoop,
    bool MustDepositCargoFirst);

/// <summary>
/// Provides a deterministic lower-bound travel estimate for construction dispatch.
/// It deliberately reports Euclidean distance as a heuristic, not a pathing guarantee.
/// </summary>
public static class WorkerTravelTimeEstimator
{
    public static WorkerArrivalEstimate? Estimate(
        UnitObservationFacts worker,
        Sc2UnitFacts workerType,
        NormalizedObservation observation,
        float targetX,
        float targetY,
        double gameLoopsPerSecond = 22.4d,
        float cargoDepositOverheadSeconds = 1.0f)
    {
        ArgumentNullException.ThrowIfNull(worker);
        ArgumentNullException.ThrowIfNull(workerType);
        ArgumentNullException.ThrowIfNull(observation);
        if (worker.Tag == 0 || worker.Alliance != UnitAlliance.Self ||
            !worker.IsLiveVisible || !worker.HasPosition ||
            observation.DeadUnitTags.Contains(worker.Tag) ||
            !worker.UnitKind.Equals(workerType.Name, StringComparison.OrdinalIgnoreCase) ||
            !float.IsFinite(targetX) || !float.IsFinite(targetY) ||
            !float.IsFinite(workerType.MovementSpeed) || workerType.MovementSpeed <= 0 ||
            !double.IsFinite(gameLoopsPerSecond) || gameLoopsPerSecond <= 0 || !float.IsFinite(cargoDepositOverheadSeconds) ||
            cargoDepositOverheadSeconds < 0 || worker.HasOrders &&
            worker.Orders.Any(order => order.TargetPositionX is null && order.TargetUnitTag is null))
            return null;

        var distance = Distance(worker.PositionX, worker.PositionY, targetX, targetY);
        var depositFirst = worker.HasCargo;
        if (depositFirst)
        {
            var townHall = observation.Units
                .Where(unit => unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                    unit.HasPosition && !observation.DeadUnitTags.Contains(unit.Tag) &&
                    IsTownHall(unit.UnitKind))
                .OrderBy(unit => DistanceSquared(worker.PositionX, worker.PositionY,
                    unit.PositionX, unit.PositionY))
                .ThenBy(unit => unit.Tag)
                .FirstOrDefault();
            if (townHall is null)
                return null;

            distance = Distance(worker.PositionX, worker.PositionY, townHall.PositionX, townHall.PositionY) +
                Distance(townHall.PositionX, townHall.PositionY, targetX, targetY);
        }

        var seconds = distance / workerType.MovementSpeed +
            (depositFirst ? cargoDepositOverheadSeconds : 0f);
        if (!float.IsFinite(seconds) || seconds < 0)
            return null;
        var loopsDouble = Math.Ceiling(seconds * gameLoopsPerSecond);
        if (loopsDouble > uint.MaxValue - observation.GameLoop)
            return null;
        var loops = (uint)loopsDouble;
        return new WorkerArrivalEstimate(
            worker.Tag, distance, seconds, loops,
            checked(observation.GameLoop + loops), depositFirst);
    }

    public static WorkerArrivalEstimate? SelectFastest(
        IEnumerable<UnitObservationFacts> workers,
        Sc2UnitFacts workerType,
        NormalizedObservation observation,
        float targetX,
        float targetY,
        double gameLoopsPerSecond = 22.4d)
    {
        ArgumentNullException.ThrowIfNull(workers);
        return workers
            .Select(worker => Estimate(worker, workerType, observation,
                targetX, targetY, gameLoopsPerSecond))
            .Where(estimate => estimate is not null)
            .OrderBy(estimate => estimate!.TravelGameLoops)
            .ThenBy(estimate => estimate!.WorkerTag)
            .FirstOrDefault();
    }

    /// <summary>
    /// Computes when to dispatch a worker so it reaches the site near the target
    /// completion loop. Negative lead is clamped to immediate dispatch.
    /// </summary>
    public static uint CalculateDispatchGameLoop(
        uint currentGameLoop,
        uint targetCompletionGameLoop,
        WorkerArrivalEstimate arrival,
        int arrivalLeadGameLoops = 0)
    {
        ArgumentNullException.ThrowIfNull(arrival);
        var desiredArrival = targetCompletionGameLoop > (uint)Math.Max(0, arrivalLeadGameLoops)
            ? targetCompletionGameLoop - (uint)Math.Max(0, arrivalLeadGameLoops)
            : 0;
        var dispatch = desiredArrival > arrival.TravelGameLoops
            ? desiredArrival - arrival.TravelGameLoops
            : 0;
        return Math.Max(currentGameLoop, dispatch);
    }

    /// <summary>Nearby calibration samples around the estimated dispatch frame.</summary>
    public static IReadOnlyList<int> CalibrationOffsetsGameLoops { get; } =
        Array.AsReadOnly(new[] { -8, -4, 0, 4, 8 });

    private static bool IsTownHall(string kind) =>
        kind.Equals("CommandCenter", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("OrbitalCommand", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("PlanetaryFortress", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Nexus", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Hatchery", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Lair", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Hive", StringComparison.OrdinalIgnoreCase);

    private static float Distance(float x1, float y1, float x2, float y2)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    private static float DistanceSquared(float x1, float y1, float x2, float y2)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        return dx * dx + dy * dy;
    }
}
