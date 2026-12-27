using SC2APIProtocol;
using SingularityBot.Observation;

namespace SingularityBot.Behavior;

/// <summary>
/// Maintains one stationary Inject Queen assignment for every completed friendly
/// Hatchery/Lair/Hive. A dead injector is replaced from the unassigned idle Queens.
/// Each Queen injects again as soon as her energy reaches the actual 25-energy cost.
/// </summary>
public sealed class ZergQueenInjectController
{
    public const float InjectEnergyCost = 25f;

    private sealed class InjectorAssignment
    {
        public ulong QueenTag { get; init; }
        public float EnergyBeforeSubmission { get; set; }
        public bool ActionPending { get; set; }
        public bool AwaitingEnergySpend { get; set; }
        public uint RetryAfterGameLoop { get; set; }
    }

    private readonly uint _injectAbilityId;
    private readonly Dictionary<ulong, InjectorAssignment> _assignments = new();
    private ulong? _mainHatcheryTag;
    private ulong? _pendingHatcheryTag;
    private ulong? _lastServedHatcheryTag;
    private uint _lastGameLoop;

    public ZergQueenInjectController(uint injectAbilityId)
    {
        if (injectAbilityId == 0)
            throw new ArgumentOutOfRangeException(nameof(injectAbilityId));
        _injectAbilityId = injectAbilityId;
    }

    /// <summary>The Queen currently assigned to the original/main town hall.</summary>
    public ulong? InjectorQueenTag =>
        _mainHatcheryTag is ulong main && _assignments.TryGetValue(main, out var assignment)
            ? assignment.QueenTag
            : null;

    /// <summary>All Queen tags currently reserved as stationary town-hall injectors.</summary>
    public IReadOnlyCollection<ulong> InjectorQueenTags =>
        _assignments.Values.Select(assignment => assignment.QueenTag).ToArray();

    public string State { get; private set; } = "WaitingForFirstQueen";
    public bool HasPendingAction => _pendingHatcheryTag.HasValue;

    public IReadOnlyList<SC2APIProtocol.Action> Advance(
        NormalizedObservation observation,
        ulong? mainHatcheryTag)
    {
        ArgumentNullException.ThrowIfNull(observation);
        _lastGameLoop = observation.GameLoop;

        var bases = observation.Units.Where(unit =>
                unit.Alliance == UnitAlliance.Self &&
                unit.IsLiveVisible &&
                !observation.DeadUnitTags.Contains(unit.Tag) &&
                unit.BuildProgress >= 1f &&
                IsBase(unit.UnitKind))
            .OrderBy(unit => unit.Tag == mainHatcheryTag ? 0 : 1)
            .ThenBy(unit => unit.Tag)
            .ToArray();

        if (bases.Length == 0)
        {
            State = "WaitingForMainHatchery";
            return Array.Empty<SC2APIProtocol.Action>();
        }

        _mainHatcheryTag = bases.Any(unit => unit.Tag == mainHatcheryTag)
            ? mainHatcheryTag
            : bases[0].Tag;

        var liveBaseTags = bases.Select(unit => unit.Tag).ToHashSet();
        foreach (var staleBaseTag in _assignments.Keys.Where(tag => !liveBaseTags.Contains(tag)).ToArray())
            _assignments.Remove(staleBaseTag);

        var orderedBases = bases;
        if (_lastServedHatcheryTag is ulong lastServedTag)
        {
            var lastIndex = Array.FindIndex(bases, unit => unit.Tag == lastServedTag);
            if (lastIndex >= 0 && bases.Length > 1)
            {
                orderedBases = Enumerable.Range(1, bases.Length)
                    .Select(offset => bases[(lastIndex + offset) % bases.Length])
                    .ToArray();
            }
        }

        foreach (var hatchery in orderedBases)
        {
            if (!_assignments.TryGetValue(hatchery.Tag, out var assignment) ||
                FindQueen(observation, assignment.QueenTag) is not UnitObservationFacts queen)
            {
                if (_pendingHatcheryTag == hatchery.Tag)
                    _pendingHatcheryTag = null;
                _assignments.Remove(hatchery.Tag);

                var alreadyAssigned = _assignments.Values.Select(value => value.QueenTag).ToHashSet();
                queen = observation.Units.Where(unit =>
                        unit.Alliance == UnitAlliance.Self &&
                        unit.IsLiveVisible &&
                        !observation.DeadUnitTags.Contains(unit.Tag) &&
                        unit.BuildProgress >= 1f &&
                        unit.UnitKind.Equals("Queen", StringComparison.OrdinalIgnoreCase) &&
                        unit.HasPosition &&
                        !unit.HasOrders &&
                        unit.Orders.Count == 0 &&
                        !alreadyAssigned.Contains(unit.Tag))
                    .OrderBy(unit => DistanceSquared(unit.PositionX, unit.PositionY,
                        hatchery.PositionX, hatchery.PositionY))
                    .ThenBy(unit => unit.Tag)
                    .FirstOrDefault();

                if (queen is null)
                {
                    State = "WaitingForUnassignedQueenAtHatchery:" + hatchery.Tag;
                    continue;
                }

                assignment = new InjectorAssignment { QueenTag = queen.Tag };
                _assignments[hatchery.Tag] = assignment;
                Console.WriteLine($"[ZergInject] Queen {queen.Tag} assigned as stationary injector for town hall {hatchery.Tag}.");
            }
            else
            {
                // Existing assignments remain stable; a Queen is not reassigned
                // merely because another Queen becomes closer to the town hall.
            }

            if (assignment.ActionPending || assignment.AwaitingEnergySpend)
            {
                if (assignment.EnergyBeforeSubmission > 0 &&
                    queen.Energy <= assignment.EnergyBeforeSubmission - InjectEnergyCost + 0.5f)
                {
                    assignment.EnergyBeforeSubmission = 0;
                    assignment.ActionPending = false;
                    assignment.AwaitingEnergySpend = false;
                    if (_pendingHatcheryTag == hatchery.Tag)
                        _pendingHatcheryTag = null;
                    State = "InjectEnergySpentAwaitingRecharge";
                    // Do not submit a second Inject in the same observation that
                    // confirms the previous command's energy spend. Let the next
                    // observation establish the Queen's ready state.
                    continue;
                }
                else
                {
                    State = "AwaitingInjectEnergySpend";
                    continue;
                }
            }

            if (observation.GameLoop < assignment.RetryAfterGameLoop)
            {
                State = "InjectAbilityRetryBackoff";
                continue;
            }

            if (queen.Energy + 0.01f < InjectEnergyCost)
            {
                State = "InjectQueenRecharging";
                continue;
            }

            assignment.EnergyBeforeSubmission = queen.Energy;
            assignment.ActionPending = true;
            _pendingHatcheryTag = hatchery.Tag;
            _lastServedHatcheryTag = hatchery.Tag;
            State = "InjectSubmitted";
            Console.WriteLine($"[ZergInject] Queen {queen.Tag} injecting town hall {hatchery.Tag}; energy={queen.Energy:F0}, threshold={InjectEnergyCost:F0}.");
            return new[]
            {
                new SC2APIProtocol.Action
                {
                    ActionRaw = new ActionRaw
                    {
                        UnitCommand = new ActionRawUnitCommand
                        {
                            AbilityId = checked((int)_injectAbilityId),
                            UnitTags = { queen.Tag },
                            TargetUnitTag = hatchery.Tag,
                            QueueCommand = false
                        }
                    }
                }
            };
        }

        if (_assignments.Count < bases.Length)
            State = "WaitingForQueenPerHatchery";
        else if (State is not ("AwaitingInjectEnergySpend" or "InjectQueenRecharging"))
            State = "AllHatcheriesHaveInjectorAssignments";
        return Array.Empty<SC2APIProtocol.Action>();
    }

    public void OnActionResult(ResponseAction response)
    {
        if (_pendingHatcheryTag is not ulong hatcheryTag ||
            !_assignments.TryGetValue(hatcheryTag, out var assignment) ||
            !assignment.ActionPending ||
            response?.Result is not { Count: > 0 })
            return;

        assignment.ActionPending = false;
        _pendingHatcheryTag = null;
        if (response.Result[0] == ActionResult.Success)
        {
            assignment.AwaitingEnergySpend = true;
            State = "InjectAcceptedAwaitingEnergySpend";
            return;
        }

        assignment.EnergyBeforeSubmission = 0;
        assignment.AwaitingEnergySpend = false;
        assignment.RetryAfterGameLoop = checked(_lastGameLoop + 112);
        State = "InjectRejected:" + response.Result[0];
        Console.WriteLine($"[ZergInject] Inject command for town hall {hatcheryTag} rejected: {response.Result[0]}.");
    }

    private static UnitObservationFacts FindQueen(NormalizedObservation observation, ulong tag) =>
        observation.Units.FirstOrDefault(unit =>
            unit.Tag == tag &&
            unit.Alliance == UnitAlliance.Self &&
            unit.IsLiveVisible &&
            !observation.DeadUnitTags.Contains(unit.Tag) &&
            unit.BuildProgress >= 1f &&
            unit.UnitKind.Equals("Queen", StringComparison.OrdinalIgnoreCase));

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
