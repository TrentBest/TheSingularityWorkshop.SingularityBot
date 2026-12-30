using SC2APIProtocol;
using SingularityBot.Observation;

namespace SingularityBot.Behavior;

/// <summary>
/// Builds one Extractor on an observed neutral geyser near the main Hatchery.
/// SC2's target-unit command performs the geyser placement; completion is
/// reconciled only from a newly observed Extractor at that geyser.
/// </summary>
public sealed class ZergExtractorController
{
    private readonly Sc2UnitFacts _drone;
    private readonly Sc2UnitFacts _extractor;
    private readonly Sc2AbilityFacts _buildAbility;
    private readonly IReadOnlySet<uint> _interruptibleGatherAbilityIds;
    private readonly HashSet<ulong> _preexistingExtractorTags = new();
    private ulong _geyserTag;
    private ulong _builderTag;
    private float _geyserX;
    private float _geyserY;
    private bool _baselineCaptured;
    private bool _actionPending;
    private bool _actionAccepted;
    private uint _lastNoGeyserLogLoop;

    public ZergExtractorController(
        Sc2UnitFacts drone,
        Sc2UnitFacts extractor,
        Sc2AbilityFacts buildAbility,
        IReadOnlySet<uint> interruptibleGatherAbilityIds)
    {
        _drone = drone ?? throw new ArgumentNullException(nameof(drone));
        _extractor = extractor ?? throw new ArgumentNullException(nameof(extractor));
        _buildAbility = buildAbility ?? throw new ArgumentNullException(nameof(buildAbility));
        _interruptibleGatherAbilityIds = interruptibleGatherAbilityIds
            ?? throw new ArgumentNullException(nameof(interruptibleGatherAbilityIds));
        if (!_drone.Name.Equals("Drone", StringComparison.OrdinalIgnoreCase) ||
            !_extractor.Name.Equals("Extractor", StringComparison.OrdinalIgnoreCase) ||
            _extractor.AbilityId == 0 || _buildAbility.AbilityId != _extractor.AbilityId ||
            !_buildAbility.IsBuilding || _extractor.MineralCost == 0)
            throw new ArgumentException("Authoritative Drone, Extractor and Extractor build ability data are inconsistent.");
    }

    public bool IsStarted { get; private set; }
    public bool IsComplete { get; private set; }
    public string State { get; private set; } = "WaitingForGeyser";
    public ulong? ExtractorTag { get; private set; }
    /// <summary>The Drone currently reserved for the pending or accepted Extractor build.</summary>
    public ulong? BuilderTag => _builderTag == 0 ? null : _builderTag;
    public ulong? GeyserTag => _geyserTag == 0 ? null : _geyserTag;
    public bool HasPendingBuildAction => _actionPending;

    public IReadOnlyList<SC2APIProtocol.Action> Advance(
        NormalizedObservation observation,
        ulong? preferredBaseTag,
        IReadOnlySet<ulong>? excludedDroneTags = null)
    {
        ArgumentNullException.ThrowIfNull(observation);
        if (!_baselineCaptured)
        {
            foreach (var unit in observation.Units.Where(unit =>
                unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                unit.UnitKind.Equals("Extractor", StringComparison.OrdinalIgnoreCase)))
            {
                _preexistingExtractorTags.Add(unit.Tag);
                ExtractorTag = unit.Tag;
                IsStarted = true;
                IsComplete |= unit.BuildProgress >= 1f;
            }
            if (IsComplete)
                State = "ExtractorAlreadyComplete";
            else if (IsStarted)
                State = "ExtractorAlreadyConstructing";
            _baselineCaptured = true;
        }

        ObserveExtractor(observation);
        ReconcileBuilder(observation);
        if (IsComplete || IsStarted || _actionAccepted || _actionPending)
            return Array.Empty<SC2APIProtocol.Action>();

        var main = observation.Units.FirstOrDefault(unit =>
            unit.Tag == preferredBaseTag && unit.Alliance == UnitAlliance.Self &&
            unit.IsLiveVisible && unit.BuildProgress >= 1f &&
            !observation.DeadUnitTags.Contains(unit.Tag) &&
            IsTownHall(unit.UnitKind));
        main ??= observation.Units.Where(unit =>
                unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                unit.BuildProgress >= 1f && !observation.DeadUnitTags.Contains(unit.Tag) &&
                IsTownHall(unit.UnitKind))
            .OrderBy(unit => unit.Tag).FirstOrDefault();
        if (main is null)
        {
            State = "WaitingForCompletedMain";
            return Array.Empty<SC2APIProtocol.Action>();
        }

        var geysers = observation.Units.Where(unit =>
            unit.Alliance == UnitAlliance.Neutral && unit.IsLiveVisible && unit.HasPosition &&
            !observation.DeadUnitTags.Contains(unit.Tag) && IsGeyser(unit.UnitKind) &&
            !observation.Units.Any(structure =>
                structure.Alliance == UnitAlliance.Self && structure.IsLiveVisible &&
                IsGasStructure(structure.UnitKind) &&
                DistanceSquared(structure.PositionX, structure.PositionY,
                    unit.PositionX, unit.PositionY) <= 9f))
            .OrderBy(unit => DistanceSquared(unit.PositionX, unit.PositionY,
                main.PositionX, main.PositionY))
            .ThenBy(unit => unit.Tag)
            .ToArray();
        if (geysers.Length == 0)
        {
            State = "WaitingForFreeMainGeyser";
            if (observation.GameLoop >= _lastNoGeyserLogLoop + 224)
            {
                _lastNoGeyserLogLoop = observation.GameLoop;
                Console.WriteLine("[ZergExtractor] Waiting for a visible, unoccupied geyser near the main Hatchery.");
            }
            return Array.Empty<SC2APIProtocol.Action>();
        }

        if (observation.Minerals < _extractor.MineralCost ||
            observation.Vespene < _extractor.VespeneCost)
        {
            State = "AwaitingExtractorResources";
            return Array.Empty<SC2APIProtocol.Action>();
        }

        var geyser = geysers[0];
        var drone = observation.Units.Where(unit =>
                unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible && unit.HasPosition &&
                !observation.DeadUnitTags.Contains(unit.Tag) &&
                unit.UnitKind.Equals(_drone.Name, StringComparison.OrdinalIgnoreCase) &&
                !unit.HasCargo &&
                !(excludedDroneTags?.Contains(unit.Tag) ?? false) &&
                (!unit.HasOrders || (unit.Orders.Count > 0 &&
                    unit.Orders.All(order => _interruptibleGatherAbilityIds.Contains(order.AbilityId)))))
            .OrderBy(unit => DistanceSquared(unit.PositionX, unit.PositionY,
                geyser.PositionX, geyser.PositionY))
            .ThenBy(unit => unit.Tag)
            .FirstOrDefault();
        if (drone is null)
        {
            State = "WaitingForAvailableDrone";
            return Array.Empty<SC2APIProtocol.Action>();
        }

        _geyserTag = geyser.Tag;
        _builderTag = drone.Tag;
        _geyserX = geyser.PositionX;
        _geyserY = geyser.PositionY;
        _actionPending = true;
        State = "ExtractorBuildSubmitted";
        Console.WriteLine($"[ZergExtractor] Submitting Extractor with Drone {_builderTag} on geyser {_geyserTag} at ({_geyserX:F1},{_geyserY:F1}).");
        return new[]
        {
            new SC2APIProtocol.Action
            {
                ActionRaw = new ActionRaw
                {
                    UnitCommand = new ActionRawUnitCommand
                    {
                        AbilityId = checked((int)_buildAbility.AbilityId),
                        UnitTags = { _builderTag },
                        TargetUnitTag = _geyserTag,
                        QueueCommand = false
                    }
                }
            }
        };
    }

    public void OnActionResult(ResponseAction response)
    {
        if (!_actionPending)
            return;
        if (response?.Result is not { Count: > 0 })
        {
            _actionPending = false;
            _builderTag = 0;
            _geyserTag = 0;
            _actionAccepted = false;
            State = "ExtractorBuildResultMissing";
            return;
        }
        _actionPending = false;
        if (response.Result[0] == ActionResult.Success)
        {
            _actionAccepted = true;
            IsStarted = true;
            State = "AwaitingObservedExtractor";
            Console.WriteLine("[ZergExtractor] Extractor build accepted; waiting for the structure to appear on the selected geyser.");
            return;
        }

        _geyserTag = 0;
        _builderTag = 0;
        State = "ExtractorBuildRejected:" + response.Result[0];
        Console.WriteLine($"[ZergExtractor] Extractor build rejected: {response.Result[0]}.");
    }

    private void ReconcileBuilder(NormalizedObservation observation)
    {
        if (_builderTag == 0)
            return;

        if (observation.DeadUnitTags.Contains(_builderTag))
        {
            _builderTag = 0;
            if (ExtractorTag is null)
            {
                IsStarted = false;
                _geyserTag = 0;
                _actionPending = false;
                _actionAccepted = false;
                State = "ExtractorBuilderDied";
            }
            return;
        }

        var builder = observation.Units.FirstOrDefault(unit =>
            unit.Tag == _builderTag && unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible);
        if (builder is null ||
            builder.UnitKind.Equals(_drone.Name, StringComparison.OrdinalIgnoreCase))
            return;

        // A Drone is consumed by the Extractor morph. The worker planner observes
        // the same non-worker transition and retires its reservation automatically.
        _builderTag = 0;
        if (!IsStarted)
            State = "AwaitingObservedExtractor";
    }

    private void ObserveExtractor(NormalizedObservation observation)
    {
        if (_geyserTag == 0)
            return;
        var extractor = observation.Units
            .Where(unit => unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                !observation.DeadUnitTags.Contains(unit.Tag) &&
                unit.UnitKind.Equals("Extractor", StringComparison.OrdinalIgnoreCase) &&
                !_preexistingExtractorTags.Contains(unit.Tag))
            .Select(unit => new
            {
                Unit = unit,
                Distance = DistanceSquared(unit.PositionX, unit.PositionY, _geyserX, _geyserY)
            })
            .Where(item => item.Distance <= 9f)
            .OrderBy(item => item.Distance)
            .FirstOrDefault();
        if (extractor is null)
            return;

        ExtractorTag = extractor.Unit.Tag;
        IsStarted = true;
        _actionAccepted = false;
        if (extractor.Unit.BuildProgress >= 1f)
        {
            IsComplete = true;
            State = "ExtractorCompleted";
            Console.WriteLine($"[ZergExtractor] Extractor {ExtractorTag} completed on geyser {_geyserTag}.");
        }
        else
            State = $"ExtractorConstruction:{extractor.Unit.BuildProgress:P0}";
    }

    private static bool IsGeyser(string kind) =>
        kind.Contains("VespeneGeyser", StringComparison.OrdinalIgnoreCase) ||
        kind.Contains("RichVespene", StringComparison.OrdinalIgnoreCase);

    private static bool IsGasStructure(string kind) =>
        kind.Equals("Extractor", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Refinery", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Assimilator", StringComparison.OrdinalIgnoreCase);

    private static bool IsTownHall(string kind) =>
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
