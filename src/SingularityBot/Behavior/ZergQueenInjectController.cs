using SC2APIProtocol;
using SingularityBot.Observation;

namespace SingularityBot.Behavior;

/// <summary>
/// Keeps one Queen assigned to the main Hatchery and injects only when her
/// energy has recharged to the amount available before the previous cast.
/// The controller never moves this Queen away from the Hatchery.
/// </summary>
public sealed class ZergQueenInjectController
{
    public const float InjectEnergyCost = 25f;

    private readonly uint _injectAbilityId;
    private readonly uint _moveAbilityId;
    private ulong _injectorQueenTag;
    private float _energyBeforeSubmission;
    private float _nextInjectEnergyThreshold = InjectEnergyCost;
    private bool _actionPending;
    private bool _awaitingEnergySpend;

    public ZergQueenInjectController(uint injectAbilityId, uint moveAbilityId)
    {
        if (injectAbilityId == 0)
            throw new ArgumentOutOfRangeException(nameof(injectAbilityId));
        if (moveAbilityId == 0)
            throw new ArgumentOutOfRangeException(nameof(moveAbilityId));
        _injectAbilityId = injectAbilityId;
        _moveAbilityId = moveAbilityId;
    }

    public ulong? InjectorQueenTag => _injectorQueenTag == 0 ? null : _injectorQueenTag;
    public string State { get; private set; } = "WaitingForFirstQueen";
    public bool HasPendingAction => _actionPending;

    public IReadOnlyList<SC2APIProtocol.Action> Advance(
        NormalizedObservation observation,
        ulong? mainHatcheryTag)
    {
        ArgumentNullException.ThrowIfNull(observation);
        if (mainHatcheryTag is not ulong hatcheryTag)
        {
            State = "WaitingForMainHatchery";
            return Array.Empty<SC2APIProtocol.Action>();
        }

        var hatchery = observation.Units.FirstOrDefault(unit =>
            unit.Tag == hatcheryTag && unit.Alliance == UnitAlliance.Self &&
            unit.IsLiveVisible && !observation.DeadUnitTags.Contains(unit.Tag) &&
            (unit.UnitKind.Equals("Hatchery", StringComparison.OrdinalIgnoreCase) ||
             unit.UnitKind.Equals("Lair", StringComparison.OrdinalIgnoreCase) ||
             unit.UnitKind.Equals("Hive", StringComparison.OrdinalIgnoreCase)));
        if (hatchery is null)
        {
            State = "WaitingForMainTownHall";
            return Array.Empty<SC2APIProtocol.Action>();
        }

        var queen = _injectorQueenTag == 0
            ? null
            : observation.Units.FirstOrDefault(unit =>
                unit.Tag == _injectorQueenTag && unit.Alliance == UnitAlliance.Self &&
                unit.IsLiveVisible && !observation.DeadUnitTags.Contains(unit.Tag) &&
                unit.UnitKind.Equals("Queen", StringComparison.OrdinalIgnoreCase));
        if (queen is null)
        {
            queen = observation.Units.Where(unit =>
                    unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                    !observation.DeadUnitTags.Contains(unit.Tag) &&
                    unit.BuildProgress >= 1f &&
                    unit.UnitKind.Equals("Queen", StringComparison.OrdinalIgnoreCase) &&
                    unit.HasPosition)
                .OrderBy(unit => DistanceSquared(unit.PositionX, unit.PositionY,
                    hatchery.PositionX, hatchery.PositionY))
                .ThenBy(unit => unit.Tag)
                .FirstOrDefault();
            if (queen is null)
            {
                State = "WaitingForFirstQueen";
                return Array.Empty<SC2APIProtocol.Action>();
            }

            _injectorQueenTag = queen.Tag;
            _nextInjectEnergyThreshold = InjectEnergyCost;
            _energyBeforeSubmission = 0;
            _actionPending = false;
            _awaitingEnergySpend = false;
            Console.WriteLine($"[ZergInject] Queen {queen.Tag} assigned as the stationary main-Hatchery injector.");
        }

        if (_actionPending || _awaitingEnergySpend)
        {
            if (_energyBeforeSubmission > 0 &&
                queen.Energy <= _energyBeforeSubmission - InjectEnergyCost + 0.5f)
            {
                _nextInjectEnergyThreshold = _energyBeforeSubmission;
                _energyBeforeSubmission = 0;
                _actionPending = false;
                _awaitingEnergySpend = false;
                State = "InjectEnergySpentAwaitingRecharge";
            }
            else
            {
                State = "AwaitingInjectEnergySpend";
                return Array.Empty<SC2APIProtocol.Action>();
            }
        }

        if (queen.Energy + 0.01f < _nextInjectEnergyThreshold)
        {
            State = "InjectQueenRecharging";
            return Array.Empty<SC2APIProtocol.Action>();
        }

        _energyBeforeSubmission = queen.Energy;
        _actionPending = true;
        State = "InjectSubmitted";
        Console.WriteLine($"[ZergInject] Queen {queen.Tag} injecting main town hall {hatchery.Tag}; energy={queen.Energy:F0}, next threshold={_nextInjectEnergyThreshold:F0}.");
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

    public void OnActionResult(ResponseAction response)
    {
        if (!_actionPending || response?.Result is not { Count: > 0 })
            return;
        _actionPending = false;
        if (response.Result[0] == ActionResult.Success)
        {
            _awaitingEnergySpend = true;
            State = "InjectAcceptedAwaitingEnergySpend";
            return;
        }

        _energyBeforeSubmission = 0;
        State = "InjectRejected:" + response.Result[0];
        Console.WriteLine($"[ZergInject] Inject command rejected: {response.Result[0]}.");
    }

    private static float DistanceSquared(float x1, float y1, float x2, float y2)
    {
        var dx = x1 - x2;
        var dy = y1 - y2;
        return dx * dx + dy * dy;
    }
}
