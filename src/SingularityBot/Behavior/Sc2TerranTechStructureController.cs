#nullable enable annotations

using SC2APIProtocol;
using SingularityBot.Observation;
using SingularityBot.Spatial;

namespace SingularityBot.Behavior;

/// <summary>
/// Sequential Terran technology and territorial-structure progression. Every
/// structure is admitted only after its prerequisite is observed, and SC2's
/// placement query validates each candidate before a worker receives a build
/// command. One construction worker is owned at a time.
/// </summary>
public sealed class Sc2TerranTechStructureController
{
    private sealed record StructureStep(string Kind, string[] Prerequisites, int DesiredCount = 1);

    private static readonly StructureStep[] Progression =
    [
        new("Factory", ["Barracks"]),
        new("Barracks", ["Barracks"], 3),
        new("EngineeringBay", ["Barracks"]),
        new("Bunker", ["Barracks"]),
        new("Starport", ["Factory"]),
        new("Armory", ["Factory"]),
        new("GhostAcademy", ["Barracks"]),
        new("FusionCore", ["Starport"]),
        new("MissileTurret", ["EngineeringBay"]),
        new("SensorTower", ["EngineeringBay"])
    ];

    private readonly List<MapPoint> _candidatePoints = new();
    private readonly List<MapPoint> _queryCandidates = new();
    private string? _requestedKind;
    private uint _requestedAbilityId;
    private string? _pendingKind;
    private uint _pendingAbilityId;
    private uint _pendingSinceGameLoop;
    private ulong? _builderTag;
    private MapPoint? _site;
    private bool _placementQueryPending;
    private uint _lastMoveSubmittedGameLoop;

    public static IReadOnlyList<string> PlannedStructureKinds =>
        Progression.Select(step => step.Kind).ToArray();
    public static int DesiredCountFor(string kind) =>
        Progression.FirstOrDefault(step => string.Equals(step.Kind, kind, StringComparison.OrdinalIgnoreCase))?.DesiredCount ?? 0;

    public string LastDecision { get; private set; } = "idle";
    public string? PendingStructureKind => _pendingKind;
    public ulong? BuilderTag => _builderTag;

    public void Reset()
    {
        _candidatePoints.Clear();
        _queryCandidates.Clear();
        _requestedKind = null;
        _requestedAbilityId = 0;
        _requestedKind = null;
        _requestedAbilityId = 0;
        _pendingKind = null;
        _pendingAbilityId = 0;
        _pendingSinceGameLoop = 0;
        _builderTag = null;
        _site = null;
        _placementQueryPending = false;
        _lastMoveSubmittedGameLoop = 0;
        LastDecision = "reset";
    }

    public SC2APIProtocol.Action? TryCreateAction(
        NormalizedObservation observation,
        SpatialMap? map,
        Sc2GameDataCatalog gameData,
        WorkerResourceAssignmentPlanner assignments,
        uint reservedMinerals = 0,
        bool allowConstruction = true,
        bool allowThirdBarracks = true)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(gameData);
        ArgumentNullException.ThrowIfNull(assignments);

        ReconcilePendingStructure(observation, assignments);
        if (_pendingKind is not null)
        {
            LastDecision = $"awaiting-{_pendingKind}-completion";
            return null;
        }
        if (!allowConstruction)
        {
            LastDecision = "construction-gated-by-opening-priorities";
            return null;
        }
        if (map is null || gameData.MoveAbilityId is not > 0)
        {
            LastDecision = "map-or-move-ability-unavailable";
            return null;
        }

        var next = Progression.FirstOrDefault(step =>
            (allowThirdBarracks || !step.Kind.Equals("Barracks", StringComparison.OrdinalIgnoreCase)) &&
            CountStructures(observation, step.Kind, completedOnly: false) < step.DesiredCount &&
            CountStructures(observation, step.Kind, completedOnly: false) ==
                CountStructures(observation, step.Kind, completedOnly: true) &&
            step.Prerequisites.All(prerequisite => HasCompletedStructure(observation, prerequisite)));
        if (next is null)
        {
            LastDecision = "terran-structure-progression-complete";
            return null;
        }
        if (_requestedKind is not null &&
            !string.Equals(_requestedKind, next.Kind, StringComparison.OrdinalIgnoreCase))
        {
            if (_builderTag is ulong staleBuilder) assignments.Unreserve(staleBuilder);
            _builderTag = null;
            _site = null;
            _requestedKind = null;
            _requestedAbilityId = 0;
            _candidatePoints.Clear();
            _queryCandidates.Clear();
            _placementQueryPending = false;
            LastDecision = "progression-changed;reselecting-construction-worker";
            return null;
        }

        if (!gameData.TryGetUniqueUnit(next.Kind, out var structureFacts) ||
            structureFacts.AbilityId == 0 ||
            !gameData.TryGetAbility(structureFacts.AbilityId, out var buildAbility) ||
            !buildAbility.Available ||
            buildAbility.Target is not (AbilityData.Types.Target.Point or AbilityData.Types.Target.PointOrUnit))
        {
            LastDecision = $"{next.Kind}:build-ability-unavailable-or-ambiguous";
            return null;
        }
        if (observation.Minerals < structureFacts.MineralCost + reservedMinerals ||
            observation.Vespene < structureFacts.VespeneCost)
        {
            LastDecision = $"{next.Kind}:waiting-for-unreserved-resources";
            return null;
        }

        var townHall = observation.Units.Where(unit =>
                unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible && unit.HasPosition &&
                IsTownHall(unit.UnitKind) && !observation.DeadUnitTags.Contains(unit.Tag))
            .OrderBy(unit => unit.Tag).FirstOrDefault();
        if (townHall is null)
        {
            LastDecision = $"{next.Kind}:no-visible-town-hall";
            return null;
        }

        if (_builderTag is ulong existingBuilder &&
            (observation.DeadUnitTags.Contains(existingBuilder) ||
             !observation.Units.Any(unit => unit.Tag == existingBuilder && IsLiveScv(unit))))
        {
            assignments.Unreserve(existingBuilder);
            _builderTag = null;
            _site = null;
            _placementQueryPending = false;
            _candidatePoints.Clear();
            _queryCandidates.Clear();
        }

        if (_builderTag is null)
        {
            _requestedKind = next.Kind;
            _requestedAbilityId = structureFacts.AbilityId;
            var points = CreateCandidates(townHall, map);
            if (points.Count == 0)
            {
                LastDecision = $"{next.Kind}:no-in-bounds-placement-candidates";
                return null;
            }
            var builder = observation.Units.Where(IsLiveScv)
                .Where(unit => !unit.HasCargo && !assignments.IsReserved(unit.Tag))
                .OrderBy(unit => DistanceSquared(unit.PositionX, unit.PositionY, points[0].X, points[0].Y))
                .ThenBy(unit => unit.Tag).FirstOrDefault();
            if (builder is null)
            {
                LastDecision = $"{next.Kind}:no-unreserved-scv";
                return null;
            }
            _builderTag = builder.Tag;
            assignments.Reserve(builder.Tag);
            _candidatePoints.Clear();
            _candidatePoints.AddRange(points);
            _placementQueryPending = true;
        }

        if (_site is null)
        {
            LastDecision = $"{next.Kind}:awaiting-sc2-placement-query";
            return null;
        }

        var worker = observation.Units.FirstOrDefault(unit =>
            unit.Tag == _builderTag && IsLiveScv(unit) && !unit.HasCargo);
        if (worker is null)
        {
            LastDecision = $"{next.Kind}:reserved-worker-not-visible";
            return null;
        }

        var distanceSquared = DistanceSquared(worker.PositionX, worker.PositionY, _site.Value.X, _site.Value.Y);
        if (distanceSquared > 2.25f)
        {
            var matchingMove = worker.Orders.Any(order =>
                order.AbilityId == gameData.MoveAbilityId &&
                order.TargetPositionX.HasValue && order.TargetPositionY.HasValue &&
                DistanceSquared(order.TargetPositionX.Value, order.TargetPositionY.Value,
                    _site.Value.X, _site.Value.Y) <= 9f);
            if (matchingMove)
            {
                LastDecision = $"{next.Kind}:builder-en-route";
                return null;
            }
            if (_lastMoveSubmittedGameLoop != 0 &&
                observation.GameLoop <= _lastMoveSubmittedGameLoop + 22)
            {
                LastDecision = $"{next.Kind}:builder-move-awaiting-observation";
                return null;
            }
            _lastMoveSubmittedGameLoop = observation.GameLoop;
            LastDecision = $"{next.Kind}:dispatch-builder={worker.Tag}";
            return PositionCommand(worker.Tag, gameData.MoveAbilityId.Value, _site.Value);
        }

        if (worker.Orders.Any(order => order.AbilityId == structureFacts.AbilityId))
        {
            LastDecision = $"{next.Kind}:build-order-observed";
            return null;
        }

        _pendingKind = next.Kind;
        _pendingAbilityId = structureFacts.AbilityId;
        _pendingSinceGameLoop = observation.GameLoop;
        LastDecision = $"{next.Kind}:build-submitted;worker={worker.Tag};site=({_site.Value.X:F1},{_site.Value.Y:F1})";
        return PositionCommand(worker.Tag, structureFacts.AbilityId, _site.Value);
    }

    public RequestQuery? TakePlacementQuery()
    {
        if (!_placementQueryPending || _builderTag is not ulong builderTag ||
            _candidatePoints.Count == 0 || _requestedKind is null || _requestedAbilityId == 0 ||
            _pendingKind is not null)
            return null;

        _placementQueryPending = false;
        _queryCandidates.Clear();
        _queryCandidates.AddRange(_candidatePoints);
        var query = new RequestQuery { IgnoreResourceRequirements = true };
        foreach (var point in _queryCandidates)
        {
            query.Placements.Add(new RequestQueryBuildingPlacement
            {
                AbilityId = checked((int)_requestedAbilityId),
                TargetPos = new Point2D { X = point.X, Y = point.Y },
                PlacingUnitTag = builderTag
            });
        }
        return query;
    }

    public void OnPlacementQueryResult(ResponseQuery? response)
    {
        if (_builderTag is null || _queryCandidates.Count == 0 || _site is not null ||
            _requestedKind is null)
            return;
        var count = Math.Min(response?.Placements.Count ?? 0, _queryCandidates.Count);
        for (var index = 0; index < count; index++)
        {
            if (response!.Placements[index].Result != ActionResult.Success)
                continue;
            _site = _queryCandidates[index];
            LastDecision = $"{_requestedKind}:placement-accepted;site=({_site.Value.X:F1},{_site.Value.Y:F1})";
            return;
        }
        _placementQueryPending = true;
        LastDecision = $"{_requestedKind}:placement-rejected;retrying";
    }

    public void OnActionResult(SC2APIProtocol.Action action, ActionResult? result)
    {
        var command = action?.ActionRaw?.UnitCommand;
        if (command is null || command.UnitTags.Count == 0 || _builderTag != command.UnitTags[0])
            return;
        if (result == ActionResult.Success)
        {
            Console.WriteLine($"[TerranStructure] ACTION ACCEPTED: kind={_pendingKind ?? _requestedKind};worker={_builderTag};ability={command.AbilityId}.");
            return;
        }

        Console.WriteLine($"[TerranStructure] ACTION REJECTED: kind={_pendingKind ?? _requestedKind};worker={_builderTag};ability={command.AbilityId};result={result}.");
        if (_pendingKind is not null)
        {
            _pendingKind = null;
            _pendingAbilityId = 0;
            _pendingSinceGameLoop = 0;
            _site = null;
            _queryCandidates.Clear();
            _placementQueryPending = true;
        }
        _lastMoveSubmittedGameLoop = 0;
    }

    private void ReconcilePendingStructure(NormalizedObservation observation, WorkerResourceAssignmentPlanner assignments)
    {
        if (_pendingKind is null)
            return;
        var structure = observation.Units.Where(unit =>
                unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                unit.UnitKind.Equals(_pendingKind, StringComparison.OrdinalIgnoreCase) &&
                !observation.DeadUnitTags.Contains(unit.Tag))
            .OrderByDescending(unit => unit.BuildProgress).ThenBy(unit => unit.Tag).FirstOrDefault();
        if (structure is not null)
        {
            if (structure.BuildProgress >= 1f)
            {
                if (_builderTag is ulong builder) assignments.Unreserve(builder);
                LastDecision = $"{_pendingKind}:completion-observed";
                _requestedKind = null;
                _requestedAbilityId = 0;
                _pendingKind = null;
                _pendingAbilityId = 0;
                _pendingSinceGameLoop = 0;
                _builderTag = null;
                _site = null;
                _candidatePoints.Clear();
                _queryCandidates.Clear();
                _lastMoveSubmittedGameLoop = 0;
            }
            else
            {
                LastDecision = $"{_pendingKind}:construction-observed;progress={structure.BuildProgress:F3}";
            }
            return;
        }

        if (_builderTag is ulong workerTag)
        {
            var worker = observation.Units.FirstOrDefault(unit => unit.Tag == workerTag && IsLiveScv(unit));
            if (worker is not null && worker.Orders.Any(order => order.AbilityId == _pendingAbilityId))
            {
                LastDecision = $"{_pendingKind}:worker-build-order-observed";
                return;
            }
        }

        if (observation.GameLoop <= _pendingSinceGameLoop + 12)
            return;

        if (_builderTag is ulong reservedBuilder) assignments.Unreserve(reservedBuilder);
        LastDecision = $"{_pendingKind}:build-not-observed;retrying";
        _pendingKind = null;
        _pendingAbilityId = 0;
        _pendingSinceGameLoop = 0;
        _builderTag = null;
        _site = null;
        _candidatePoints.Clear();
        _queryCandidates.Clear();
        _placementQueryPending = false;
        _lastMoveSubmittedGameLoop = 0;
    }

    private static int CountStructures(NormalizedObservation observation, string kind, bool completedOnly) =>
        observation.Units.Count(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            (!completedOnly || unit.BuildProgress >= 1f) &&
            unit.UnitKind.Equals(kind, StringComparison.OrdinalIgnoreCase) &&
            !observation.DeadUnitTags.Contains(unit.Tag));

    private static bool HasCompletedStructure(NormalizedObservation observation, string kind) =>
        CountStructures(observation, kind, completedOnly: true) > 0;

    private static IReadOnlyList<MapPoint> CreateCandidates(UnitObservationFacts townHall, SpatialMap map)
    {
        var origin = new MapPoint(townHall.PositionX, townHall.PositionY);
        var forward = (map.Center - origin).Normalize();
        var lateral = new MapPoint(-forward.Y, forward.X);
        var offsets = new (float Forward, float Lateral)[]
        {
            (5f, 0), (5f, 3), (5f, -3), (5f, 6), (5f, -6),
            (8f, 0), (8f, 3), (8f, -3), (8f, 6), (8f, -6),
            (11f, 0), (11f, 3), (11f, -3), (11f, 6), (11f, -6)
        };
        return offsets.Select(offset => origin + forward * offset.Forward + lateral * offset.Lateral)
            .Where(map.Bounds.Contains).ToArray();
    }

    private static bool IsLiveScv(UnitObservationFacts unit) =>
        unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
        unit.UnitKind.Equals("SCV", StringComparison.OrdinalIgnoreCase);

    private static bool IsTownHall(string kind) =>
        kind.Equals("CommandCenter", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("OrbitalCommand", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("PlanetaryFortress", StringComparison.OrdinalIgnoreCase);

    private static SC2APIProtocol.Action PositionCommand(ulong tag, uint abilityId, MapPoint target) =>
        new()
        {
            ActionRaw = new ActionRaw
            {
                UnitCommand = new ActionRawUnitCommand
                {
                    AbilityId = checked((int)abilityId),
                    UnitTags = { tag },
                    TargetWorldSpacePos = new Point2D { X = target.X, Y = target.Y },
                    QueueCommand = false
                }
            }
        };

    private static float DistanceSquared(float x1, float y1, float x2, float y2)
    {
        var dx = x1 - x2;
        var dy = y1 - y2;
        return dx * dx + dy * dy;
    }
}
