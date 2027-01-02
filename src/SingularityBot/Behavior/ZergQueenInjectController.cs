using SC2APIProtocol;
using SingularityBot.Observation;

namespace SingularityBot.Behavior;

/// <summary>
/// Issues at most one Queen Inject command at a time and reconciles completion
/// from the authoritative Hatchery buff. Energy and ability identities are
/// supplied by the live SC2 observation/game-data catalog.
/// </summary>
public sealed class ZergQueenInjectController : IDisposable
{
    public const float InjectEnergyCost = 25f;
    private const uint ResolutionTimeoutGameLoops = 224;
    private const uint RetryDelayGameLoops = 32;

    private readonly uint _injectAbilityId;
    private readonly uint _injectBuffId;
    private ulong _pendingQueenTag;
    private ulong _pendingHatcheryTag;
    private uint _submittedGameLoop;
    private uint _retryAfterGameLoop;
    private bool _actionAccepted;
    private ulong _nextActionId;
    private ulong _pendingActionId;
    private bool _disposed;

    public ZergQueenInjectController(uint injectAbilityId, uint injectBuffId)
    {
        if (injectAbilityId == 0)
            throw new ArgumentOutOfRangeException(nameof(injectAbilityId));
        if (injectBuffId == 0)
            throw new ArgumentOutOfRangeException(nameof(injectBuffId));
        _injectAbilityId = injectAbilityId;
        _injectBuffId = injectBuffId;
    }

    public bool HasPendingAction => _pendingQueenTag != 0;
    /// <summary>Correlation identity for the currently pending Inject submission.</summary>
    public ulong? PendingActionId => _pendingActionId == 0 ? null : _pendingActionId;
    public ulong? PendingQueenTag => _pendingQueenTag == 0 ? null : _pendingQueenTag;
    public ulong? PendingHatcheryTag => _pendingHatcheryTag == 0 ? null : _pendingHatcheryTag;
    public string State { get; private set; } = "WaitingForQueenAndHatchery";

    public IReadOnlyList<SC2APIProtocol.Action> Advance(NormalizedObservation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        if (_disposed)
            return Array.Empty<SC2APIProtocol.Action>();
        var friendlies = observation.Units.Where(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            !observation.DeadUnitTags.Contains(unit.Tag)).ToArray();

        if (_pendingQueenTag != 0)
        {
            var hatchery = friendlies.FirstOrDefault(unit => unit.Tag == _pendingHatcheryTag);
            var queen = friendlies.FirstOrDefault(unit => unit.Tag == _pendingQueenTag);
            if (hatchery is null || queen is null)
            {
                ClearPending();
                State = "PendingInjectTargetLost";
                return Array.Empty<SC2APIProtocol.Action>();
            }
            else if (hatchery.BuffIds.Contains(_injectBuffId))
            {
                ClearPending();
                State = "InjectObserved";
                return Array.Empty<SC2APIProtocol.Action>();
            }
            else if (queen.Orders.Any(order =>
                order.AbilityId == _injectAbilityId &&
                order.TargetUnitTag == _pendingHatcheryTag))
            {
                _actionAccepted = true;
                State = "InjectOrderObserved";
                return Array.Empty<SC2APIProtocol.Action>();
            }
            else if (_actionAccepted &&
                observation.GameLoop < _submittedGameLoop + ResolutionTimeoutGameLoops)
            {
                State = "AwaitingInjectBuff";
                return Array.Empty<SC2APIProtocol.Action>();
            }
            else if (observation.GameLoop < _submittedGameLoop + ResolutionTimeoutGameLoops)
            {
                State = "InjectResultUnresolved";
                return Array.Empty<SC2APIProtocol.Action>();
            }
            else
            {
                ClearPending();
                _retryAfterGameLoop = checked(observation.GameLoop + RetryDelayGameLoops);
                State = "InjectResolutionTimedOut";
                return Array.Empty<SC2APIProtocol.Action>();
            }
        }

        if (observation.GameLoop < _retryAfterGameLoop)
            return Array.Empty<SC2APIProtocol.Action>();

        var availableHatcheries = friendlies.Where(unit =>
            unit.BuildProgress >= 1f && IsTownHall(unit.UnitKind) &&
            !unit.BuffIds.Contains(_injectBuffId))
            .OrderBy(unit => unit.Tag).ToArray();
        var availableQueens = friendlies.Where(unit =>
            unit.UnitKind.Equals("Queen", StringComparison.OrdinalIgnoreCase) &&
            unit.Energy >= InjectEnergyCost && !unit.HasOrders)
            .OrderByDescending(unit => unit.Energy)
            .ThenBy(unit => unit.Tag).ToArray();

        foreach (var hatchery in availableHatcheries)
        {
            var queen = availableQueens.FirstOrDefault();
            if (queen is null)
                break;

            _pendingQueenTag = queen.Tag;
            _pendingHatcheryTag = hatchery.Tag;
            _pendingActionId = checked(++_nextActionId);
            _submittedGameLoop = observation.GameLoop;
            _actionAccepted = false;
            State = "InjectSubmitted";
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

        State = availableQueens.Length == 0
            ? "WaitingForQueenEnergyOrAvailability"
            : "AllCompletedTownHallsInjected";
        return Array.Empty<SC2APIProtocol.Action>();
    }

    public void OnActionResult(ActionResult? result, uint gameLoop) =>
        OnActionResult(result, gameLoop, PendingActionId);

    /// <summary>
    /// Resolves only the submission whose identity was captured when its action
    /// result route was registered. A late result cannot mutate a newer Inject.
    /// </summary>
    public void OnActionResult(ActionResult? result, uint gameLoop, ulong? actionId)
    {
        if (_disposed)
            return;
        // Once SC2 has accepted this command, a contradictory duplicate result
        // must not revoke the pending operation. The authoritative Hatchery buff
        // (or the bounded observation timeout) resolves it.
        if (_pendingQueenTag == 0 || !result.HasValue || !actionId.HasValue ||
            actionId.Value != _pendingActionId || _actionAccepted)
            return;
        if (result.Value == ActionResult.Success)
        {
            _actionAccepted = true;
            State = "InjectAcceptedAwaitingBuff";
            return;
        }

        ClearPending();
        _retryAfterGameLoop = checked(gameLoop + RetryDelayGameLoops);
        State = "InjectRejected:" + result.Value;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        ClearPending();
        State = "Disposed";
    }

    private void ClearPending()
    {
        _pendingQueenTag = 0;
        _pendingHatcheryTag = 0;
        _pendingActionId = 0;
        _submittedGameLoop = 0;
        _actionAccepted = false;
    }

    private static bool IsTownHall(string kind) =>
        kind.Equals("Hatchery", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Lair", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Hive", StringComparison.OrdinalIgnoreCase);
}
