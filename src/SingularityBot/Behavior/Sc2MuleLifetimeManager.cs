#nullable enable annotations

using SC2APIProtocol;
using SingularityBot.Observation;

namespace SingularityBot.Behavior;

/// <summary>
/// Prevents a temporary MULE from beginning a mineral trip it cannot reasonably
/// return from before its authoritative SC2 timed life expires.
/// </summary>
public sealed class Sc2MuleLifetimeManager
{
    private const float ReturnSafetySeconds = 1.5f;
    // A conservative allowance for finishing the current harvest interaction.
    // The exact remaining lifetime and movement speed are still read from SC2.
    private const float HarvestCommitmentAllowanceSeconds = 5f;
    private const uint RetryDelayGameLoops = 8;

    private readonly Dictionary<ulong, uint> _lastReturnCommandLoops = new();

    public string LastReturnDiagnostic { get; private set; } = "none";

    public void Reset()
    {
        _lastReturnCommandLoops.Clear();
        LastReturnDiagnostic = "none";
    }

    /// <summary>
    /// Creates at most one return-to-town-hall command per frame. MULEs already
    /// carrying cargo are redirected when their remaining life approaches the
    /// measured travel time; empty MULEs are peeled off a mineral order before
    /// they can commit to a harvest that is unlikely to return in time.
    /// </summary>
    public SC2APIProtocol.Action TryCreateAction(
        NormalizedObservation observation,
        Sc2GameDataCatalog gameData)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(gameData);
        LastReturnDiagnostic = "none";

        if (!observation.CapturedFields.HasFlag(ObservationFields.TimedLife) ||
            !observation.CapturedFields.HasFlag(ObservationFields.Position) ||
            !observation.CapturedFields.HasFlag(ObservationFields.OrderDetails))
            return null;

        if (gameData.SmartAbilityId is not > 0 ||
            !gameData.TryGetUniqueUnit("MULE", out var muleType) ||
            !float.IsFinite(muleType.MovementSpeed) || muleType.MovementSpeed <= 0)
            return null;

        var townHalls = observation.Units
            .Where(unit => unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                unit.HasPosition && !observation.DeadUnitTags.Contains(unit.Tag) &&
                IsTownHall(unit.UnitKind))
            .ToArray();
        if (townHalls.Length == 0)
            return null;

        var mineralTags = observation.Units
            .Where(unit => unit.Alliance == UnitAlliance.Neutral && unit.IsLiveVisible &&
                unit.HasPosition && unit.UnitKind.StartsWith("MineralField", StringComparison.OrdinalIgnoreCase) &&
                !observation.DeadUnitTags.Contains(unit.Tag))
            .Select(unit => unit.Tag)
            .ToHashSet();
        if (mineralTags.Count == 0)
            return null;

        foreach (var mule in observation.Units
            .Where(unit => unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                unit.HasPosition && unit.UnitKind.Equals("MULE", StringComparison.OrdinalIgnoreCase) &&
                !observation.DeadUnitTags.Contains(unit.Tag))
            .OrderBy(unit => unit.Tag))
        {
            if (mule.TimedLifeMaximumGameLoops <= 0 ||
                mule.TimedLifeRemainingGameLoops <= 0)
                continue;

            var currentTargetTag = mule.Orders
                .Where(order => order.TargetUnitTag.HasValue)
                .Select(order => order.TargetUnitTag)
                .FirstOrDefault();
            var isMiningMineral = currentTargetTag is ulong targetTag &&
                mineralTags.Contains(targetTag);
            if (!mule.HasCargo && !isMiningMineral)
                continue;

            var townHall = townHalls
                .Select(unit => new
                {
                    Unit = unit,
                    DistanceSquared = DistanceSquared(mule.PositionX, mule.PositionY, unit.PositionX, unit.PositionY)
                })
                .OrderBy(candidate => candidate.DistanceSquared)
                .ThenBy(candidate => candidate.Unit.Tag)
                .First().Unit;

            // A cargo-bearing MULE already targeting any town hall is returning.
            // Do not overwrite that valid order with a new command.
            if (mule.HasCargo && mule.Orders.Any(order =>
                    order.TargetUnitTag is ulong target && townHalls.Any(baseUnit => baseUnit.Tag == target)))
                continue;

            var travelSeconds = MathF.Sqrt(DistanceSquared(
                mule.PositionX, mule.PositionY, townHall.PositionX, townHall.PositionY)) /
                muleType.MovementSpeed;
            var remainingSeconds = mule.TimedLifeRemainingGameLoops /
                OpeningConstructionSchedule.GameLoopsPerSecond;
            var requiredReturnWindow = travelSeconds + ReturnSafetySeconds +
                (mule.HasCargo ? 0f : HarvestCommitmentAllowanceSeconds);
            if (remainingSeconds > requiredReturnWindow)
                continue;

            if (_lastReturnCommandLoops.TryGetValue(mule.Tag, out var lastCommandLoop) &&
                observation.GameLoop <= lastCommandLoop + RetryDelayGameLoops)
                continue;

            _lastReturnCommandLoops[mule.Tag] = observation.GameLoop;
            LastReturnDiagnostic = $"unit={mule.Tag};townHall={townHall.Tag};remaining={mule.TimedLifeRemainingGameLoops} loops;travel={travelSeconds:F2}s;required={requiredReturnWindow:F2}s;cargo={mule.HasCargo}";
            var command = new ActionRawUnitCommand
            {
                AbilityId = checked((int)gameData.SmartAbilityId.Value),
                QueueCommand = false,
                TargetUnitTag = townHall.Tag
            };
            command.UnitTags.Add(mule.Tag);
            return new SC2APIProtocol.Action
            {
                ActionRaw = new ActionRaw
                {
                    UnitCommand = command
                }
            };
        }

        foreach (var staleTag in _lastReturnCommandLoops.Keys
            .Where(tag => observation.DeadUnitTags.Contains(tag) ||
                !observation.Units.Any(unit => unit.Tag == tag && unit.IsLiveVisible))
            .ToArray())
            _lastReturnCommandLoops.Remove(staleTag);

        return null;
    }

    private static bool IsTownHall(string unitKind) =>
        unitKind.Equals("CommandCenter", StringComparison.OrdinalIgnoreCase) ||
        unitKind.Equals("OrbitalCommand", StringComparison.OrdinalIgnoreCase) ||
        unitKind.Equals("PlanetaryFortress", StringComparison.OrdinalIgnoreCase);

    private static float DistanceSquared(float x1, float y1, float x2, float y2)
    {
        var dx = x1 - x2;
        var dy = y1 - y2;
        return dx * dx + dy * dy;
    }
}
