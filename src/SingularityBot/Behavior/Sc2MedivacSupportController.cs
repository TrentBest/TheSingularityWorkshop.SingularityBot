#nullable enable annotations

using SC2APIProtocol;
using SingularityBot.Observation;

namespace SingularityBot.Behavior;

/// <summary>
/// Terran air-support slice: produce Medivacs from an observed Starport and
/// keep them attached to damaged or slower friendly forces. Critically injured
/// ground units can be loaded and evacuated to a town hall outside visible
/// enemy threat range. Ability IDs are resolved from the current match data.
/// </summary>
public sealed class Sc2MedivacSupportController
{
    private const uint BoostRetryGameLoops = 314; // approximately fourteen game seconds at 22.4 loops/second
    private const float RescueHealthFraction = 0.25f;
    private const float RescueThreatRadius = 12f;
    private const float LoadRange = 4.5f;
    private const float UnloadRange = 5f;
    private readonly Dictionary<ulong, uint> _lastBoostAttempt = new();
    private readonly Dictionary<ulong, (uint GameLoop, bool IsUnload)> _pendingTransportCommands = new();
    private ulong? _pendingTrainingProducerTag;
    private uint _pendingTrainingAbilityId;
    private uint _pendingTrainingGameLoop;
    private int _medivacCountAtTrainingSubmission;

    public string LastDecision { get; private set; } = "not-evaluated";
    public string LastProductionDecision { get; private set; } = "not-evaluated";

    public void Reset()
    {
        _lastBoostAttempt.Clear();
        _pendingTransportCommands.Clear();
        _pendingTrainingProducerTag = null;
        _pendingTrainingAbilityId = 0;
        _pendingTrainingGameLoop = 0;
        _medivacCountAtTrainingSubmission = 0;
        LastDecision = "not-evaluated";
        LastProductionDecision = "not-evaluated";
    }

    /// <summary>
    /// Produces up to two Medivacs when a completed Factory and idle Starport
    /// are observed. This is deliberately demand-limited and never assumes a
    /// structure or prerequisite exists merely because it was requested.
    /// </summary>
    public SC2APIProtocol.Action? TryCreateTrainingAction(
        NormalizedObservation observation,
        Sc2GameDataCatalog gameData,
        uint reservedMinerals = 0,
        int desiredCount = 2)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(gameData);
        LastProductionDecision = "not-evaluated";

        if (!gameData.TryGetUniqueUnit("Medivac", out var medivacFacts) ||
            medivacFacts.AbilityId == 0 ||
            medivacFacts.MineralCost == 0 ||
            medivacFacts.VespeneCost == 0)
        {
            LastProductionDecision = "medivac-game-data-unavailable-or-ambiguous";
            return null;
        }

        var observedMedivacCount = observation.Units.Count(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            unit.UnitKind.Equals("Medivac", StringComparison.OrdinalIgnoreCase) &&
            !observation.DeadUnitTags.Contains(unit.Tag));
        if (_pendingTrainingProducerTag is ulong pendingProducer)
        {
            var pendingObserved = observation.Units.Any(unit =>
                unit.Tag == pendingProducer && unit.IsLiveVisible &&
                unit.Orders.Any(order => order.AbilityId == _pendingTrainingAbilityId));
            if (pendingObserved || observedMedivacCount > _medivacCountAtTrainingSubmission)
            {
                _pendingTrainingProducerTag = null;
                _pendingTrainingAbilityId = 0;
            }
            else if (observation.GameLoop <= _pendingTrainingGameLoop + 8)
            {
                LastProductionDecision = "awaiting-medivac-training-order-observation";
                return null;
            }
            else
            {
                LastProductionDecision = "medivac-training-observation-timeout;retrying";
                _pendingTrainingProducerTag = null;
                _pendingTrainingAbilityId = 0;
            }
        }

        var factories = observation.Units.Where(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            unit.UnitKind.Equals("Factory", StringComparison.OrdinalIgnoreCase) &&
            unit.BuildProgress >= 1f && !observation.DeadUnitTags.Contains(unit.Tag)).ToArray();
        if (factories.Length == 0)
        {
            LastProductionDecision = "completed-factory-not-observed";
            return null;
        }

        var starports = observation.Units.Where(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            unit.UnitKind.Equals("Starport", StringComparison.OrdinalIgnoreCase) &&
            unit.BuildProgress >= 1f && !observation.DeadUnitTags.Contains(unit.Tag)).ToArray();
        if (starports.Length == 0)
        {
            LastProductionDecision = "completed-starport-not-observed";
            return null;
        }

        var medivacs = observedMedivacCount;
        var trainingOrderObserved = starports.Any(starport =>
            starport.Orders.Any(order => order.AbilityId == medivacFacts.AbilityId));
        if (trainingOrderObserved)
        {
            LastProductionDecision = "medivac-training-order-observed";
            return null;
        }
        if (medivacs >= Math.Max(0, desiredCount))
        {
            LastProductionDecision = "desired-medivac-count-reached";
            return null;
        }

        var producer = starports.OrderBy(unit => unit.Tag).FirstOrDefault(unit => !unit.HasOrders);
        if (producer is null)
        {
            LastProductionDecision = "no-idle-starport";
            return null;
        }

        if (observation.Minerals < medivacFacts.MineralCost + reservedMinerals ||
            observation.Vespene < medivacFacts.VespeneCost)
        {
            LastProductionDecision = "insufficient-unreserved-resources";
            return null;
        }
        if (observation.FoodCap < observation.FoodUsed ||
            observation.FoodCap - observation.FoodUsed < medivacFacts.FoodRequired)
        {
            LastProductionDecision = "insufficient-supply";
            return null;
        }

        _pendingTrainingProducerTag = producer.Tag;
        _pendingTrainingAbilityId = medivacFacts.AbilityId;
        _pendingTrainingGameLoop = observation.GameLoop;
        _medivacCountAtTrainingSubmission = medivacs;
        LastProductionDecision = $"submitted;producer={producer.Tag};medivacs={medivacs};target={desiredCount}";
        return UnitCommand(producer.Tag, medivacFacts.AbilityId);
    }

    /// <summary>
    /// Executes one support action per Medivac per frame. SC2's native Medivac
    /// healing remains automatic; positioning keeps the transport in healing
    /// range. Rescue load/unload and afterburner abilities are attempted only
    /// when their match-resolved ability metadata supports the target form.
    /// </summary>
    public IReadOnlyList<SC2APIProtocol.Action> TryCreateSupportActions(
        NormalizedObservation observation,
        ResponseObservation rawObservation,
        Sc2GameDataCatalog gameData)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(gameData);
        LastDecision = "no-medivac-observed";

        if (!observation.CapturedFields.HasFlag(ObservationFields.Health) ||
            !observation.CapturedFields.HasFlag(ObservationFields.Position) ||
            !observation.CapturedFields.HasFlag(ObservationFields.Mobility) ||
            !observation.CapturedFields.HasFlag(ObservationFields.OrderDetails))
        {
            LastDecision = "required-observation-fields-not-captured";
            return Array.Empty<SC2APIProtocol.Action>();
        }

        if (gameData.MoveAbilityId is not > 0)
        {
            LastDecision = "generic-move-ability-unavailable";
            return Array.Empty<SC2APIProtocol.Action>();
        }

        var medivacs = observation.Units.Where(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible && unit.HasPosition &&
            unit.UnitKind.Equals("Medivac", StringComparison.OrdinalIgnoreCase) &&
            !observation.DeadUnitTags.Contains(unit.Tag)).OrderBy(unit => unit.Tag).ToArray();
        if (medivacs.Length == 0)
            return Array.Empty<SC2APIProtocol.Action>();

        var rawUnits = rawObservation?.Observation?.RawData?.Units;
        var rawByTag = rawUnits?.Where(unit => unit.Tag != 0).ToDictionary(unit => unit.Tag)
            ?? new Dictionary<ulong, SC2APIProtocol.Unit>();
        var friendly = observation.Units.Where(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible && unit.HasPosition &&
            !observation.DeadUnitTags.Contains(unit.Tag)).ToArray();
        var enemies = observation.Units.Where(unit =>
            unit.Alliance == UnitAlliance.Enemy && unit.IsLiveVisible && unit.HasPosition &&
            !observation.DeadUnitTags.Contains(unit.Tag)).ToArray();
        var actions = new List<SC2APIProtocol.Action>();
        var decisions = new List<string>();

        foreach (var medivac in medivacs)
        {
            rawByTag.TryGetValue(medivac.Tag, out var rawMedivac);
            var passengers = rawMedivac?.Passengers.Select(passenger => passenger.Tag)
                .Where(tag => tag != 0).ToArray() ?? Array.Empty<ulong>();

            if (_pendingTransportCommands.TryGetValue(medivac.Tag, out var pendingTransport))
            {
                if (passengers.Length > 0 && !pendingTransport.IsUnload ||
                    passengers.Length == 0 && pendingTransport.IsUnload)
                    _pendingTransportCommands.Remove(medivac.Tag);
                else if (observation.GameLoop <= pendingTransport.GameLoop + 8)
                {
                    decisions.Add($"medivac={medivac.Tag}:awaiting-transport-command-observation");
                    continue;
                }
                else
                {
                    _pendingTransportCommands.Remove(medivac.Tag);
                }
            }

            if (passengers.Length > 0)
            {
                var safeBase = FindSafeTownHall(medivac, friendly, enemies);
                if (safeBase is null)
                {
                    decisions.Add($"medivac={medivac.Tag}:evacuation-holding-no-safe-drop");
                    continue;
                }

                var distanceSquared = DistanceSquared(medivac.PositionX, medivac.PositionY,
                    safeBase.PositionX, safeBase.PositionY);
                if (distanceSquared > UnloadRange * UnloadRange)
                {
                    actions.Add(PositionCommand(medivac.Tag, gameData.MoveAbilityId, safeBase.PositionX, safeBase.PositionY));
                    decisions.Add($"medivac={medivac.Tag}:evacuation-transit;passengers={passengers.Length};safeBase={safeBase.Tag}");
                    continue;
                }

                var unloadId = FindUniqueAbilityId(gameData, "UnloadAllAt");
                if (unloadId is uint unloadAbilityId &&
                    gameData.TryGetAbility(unloadAbilityId, out var unload) &&
                    unload.Available && unload.Target == AbilityData.Types.Target.Point)
                {
                    actions.Add(PositionCommand(medivac.Tag, unloadAbilityId, safeBase.PositionX, safeBase.PositionY));
                    _pendingTransportCommands[medivac.Tag] = (observation.GameLoop, true);
                    decisions.Add($"medivac={medivac.Tag}:unload-submitted;passengers={passengers.Length};safeBase={safeBase.Tag}");
                }
                else
                {
                    decisions.Add($"medivac={medivac.Tag}:unload-ability-unavailable-or-ambiguous");
                }
                continue;
            }

            var rescue = friendly
                .Where(unit => IsTransportableGroundUnit(unit.UnitKind) && !unit.IsFlying && unit.HealthMax > 0)
                .Select(unit => new
                {
                    Unit = unit,
                    HealthFraction = unit.Health / unit.HealthMax,
                    DistanceSquared = DistanceSquared(medivac.PositionX, medivac.PositionY,
                        unit.PositionX, unit.PositionY),
                    ThreatDistanceSquared = enemies.Select(enemy => DistanceSquared(
                        unit.PositionX, unit.PositionY, enemy.PositionX, enemy.PositionY))
                        .DefaultIfEmpty(float.PositiveInfinity).Min(),
                    NearbyThreatCount = enemies.Count(enemy => DistanceSquared(
                        unit.PositionX, unit.PositionY, enemy.PositionX, enemy.PositionY) <= 64f)
                })
                .Where(candidate => candidate.ThreatDistanceSquared <= RescueThreatRadius * RescueThreatRadius &&
                    (candidate.HealthFraction <= RescueHealthFraction ||
                     IsHighValueGroundUnit(candidate.Unit.UnitKind) &&
                     (candidate.HealthFraction <= 0.70f || candidate.NearbyThreatCount >= 3)))
                .OrderBy(candidate => candidate.ThreatDistanceSquared)
                .ThenBy(candidate => candidate.HealthFraction)
                .ThenBy(candidate => candidate.DistanceSquared)
                .ThenBy(candidate => candidate.Unit.Tag)
                .FirstOrDefault();

            if (rescue is not null)
            {
                if (rescue.DistanceSquared > LoadRange * LoadRange)
                {
                    if (HasMatchingPositionOrder(medivac, gameData.MoveAbilityId, rescue.Unit.PositionX, rescue.Unit.PositionY))
                    {
                        if (rescue.DistanceSquared <= 400f &&
                            FindUniqueAbilityId(gameData, "MedivacIgniteAfterburners") is uint boostId &&
                            gameData.TryGetAbility(boostId, out var boost) && boost.Available &&
                            (!_lastBoostAttempt.TryGetValue(medivac.Tag, out var lastBoost) ||
                             observation.GameLoop >= lastBoost + BoostRetryGameLoops))
                        {
                            actions.Add(UnitCommand(medivac.Tag, boostId));
                            _lastBoostAttempt[medivac.Tag] = observation.GameLoop;
                            decisions.Add($"medivac={medivac.Tag}:afterburners-attempted-during-rescue-approach;target={rescue.Unit.Tag}");
                        }
                        else
                        {
                            decisions.Add($"medivac={medivac.Tag}:rescue-approach-in-progress;target={rescue.Unit.Tag}");
                        }
                    }
                    else
                    {
                        actions.Add(PositionCommand(medivac.Tag, gameData.MoveAbilityId,
                            rescue.Unit.PositionX, rescue.Unit.PositionY));
                        decisions.Add($"medivac={medivac.Tag}:rescue-approach;target={rescue.Unit.Tag}");
                    }
                }
                else
                {
                    var loadId = FindUniqueAbilityId(gameData, "MedivacLoad");
                    var load = loadId is uint resolvedLoad &&
                               gameData.TryGetAbility(resolvedLoad, out var loadAbility) &&
                               loadAbility.Available &&
                               loadAbility.Target is AbilityData.Types.Target.Unit or AbilityData.Types.Target.PointOrUnit
                        ? resolvedLoad
                        : gameData.SmartAbilityId ?? 0;
                    if (load > 0)
                    {
                        actions.Add(UnitTargetCommand(medivac.Tag, load, rescue.Unit.Tag));
                        _pendingTransportCommands[medivac.Tag] = (observation.GameLoop, false);
                        decisions.Add($"medivac={medivac.Tag}:rescue-load-attempted;target={rescue.Unit.Tag}");
                    }
                    else
                    {
                        decisions.Add($"medivac={medivac.Tag}:rescue-load-ability-unavailable");
                    }
                }
                continue;
            }

            // Medivac healing is automatic in SC2. Keep the transport near the
            // most injured biological unit, otherwise escort the slowest valuable
            // ground combat unit. This also supports retreating formations.
            var healingTarget = friendly
                .Where(unit => IsHealableBiological(unit.UnitKind) &&
                    unit.HealthMax > 0 && unit.Health / unit.HealthMax < 0.92f)
                .OrderBy(unit => unit.Health / unit.HealthMax)
                .ThenBy(unit => DistanceSquared(medivac.PositionX, medivac.PositionY,
                    unit.PositionX, unit.PositionY))
                .ThenBy(unit => unit.Tag)
                .FirstOrDefault();

            var escortTarget = healingTarget ?? friendly
                .Where(unit => IsEscortCandidate(unit.UnitKind) && !unit.IsFlying)
                .Select(unit => new
                {
                    Unit = unit,
                    Speed = gameData.TryGetUniqueUnit(unit.UnitKind, out var facts) ? facts.MovementSpeed : float.MaxValue
                })
                .OrderByDescending(candidate => candidate.Speed < float.MaxValue ? 1f / Math.Max(0.1f, candidate.Speed) : 0f)
                .ThenBy(candidate => DistanceSquared(medivac.PositionX, medivac.PositionY,
                    candidate.Unit.PositionX, candidate.Unit.PositionY))
                .ThenBy(candidate => candidate.Unit.Tag)
                .Select(candidate => candidate.Unit)
                .FirstOrDefault();

            if (escortTarget is null)
            {
                decisions.Add($"medivac={medivac.Tag}:idle-no-compatible-support-target");
                continue;
            }

            if (DistanceSquared(medivac.PositionX, medivac.PositionY,
                    escortTarget.PositionX, escortTarget.PositionY) > 25f &&
                !HasMatchingPositionOrder(medivac, gameData.MoveAbilityId,
                    escortTarget.PositionX, escortTarget.PositionY))
            {
                actions.Add(PositionCommand(medivac.Tag, gameData.MoveAbilityId,
                    escortTarget.PositionX, escortTarget.PositionY));
            }
            decisions.Add($"medivac={medivac.Tag}:healing-escort;target={escortTarget.Tag};injured={healingTarget is not null}");
        }

        LastDecision = decisions.Count == 0 ? "no-action-required" : string.Join(" | ", decisions);
        return actions;
    }

    public void OnActionResult(SC2APIProtocol.Action action, ActionResult? result)
    {
        var command = action?.ActionRaw?.UnitCommand;
        if (command is null || command.UnitTags.Count == 0)
            return;
        var tag = command.UnitTags[0];
        if (result != ActionResult.Success)
        {
            _pendingTransportCommands.Remove(tag);
            _lastBoostAttempt.Remove(tag);
            if (_pendingTrainingProducerTag == tag && _pendingTrainingAbilityId == (uint)Math.Max(0, command.AbilityId))
            {
                _pendingTrainingProducerTag = null;
                _pendingTrainingAbilityId = 0;
            }
            Console.WriteLine($"[Medivac] ACTION REJECTED: unit={tag};ability={command.AbilityId};result={result}.");
        }
        else
        {
            Console.WriteLine($"[Medivac] ACTION ACCEPTED: unit={tag};ability={command.AbilityId}.");
        }
    }

    private static UnitObservationFacts? FindSafeTownHall(
        UnitObservationFacts medivac,
        IReadOnlyList<UnitObservationFacts> friendly,
        IReadOnlyList<UnitObservationFacts> enemies)
    {
        return friendly.Where(unit => IsTownHall(unit.UnitKind))
            .Select(unit => new
            {
                Unit = unit,
                EnemyDistanceSquared = enemies.Count == 0
                    ? float.PositiveInfinity
                    : enemies.Min(enemy => DistanceSquared(unit.PositionX, unit.PositionY,
                        enemy.PositionX, enemy.PositionY)),
                MedivacDistanceSquared = DistanceSquared(medivac.PositionX, medivac.PositionY,
                    unit.PositionX, unit.PositionY)
            })
            .Where(candidate => candidate.EnemyDistanceSquared >= 64f)
            .OrderBy(candidate => candidate.MedivacDistanceSquared)
            .ThenByDescending(candidate => candidate.EnemyDistanceSquared)
            .ThenBy(candidate => candidate.Unit.Tag)
            .Select(candidate => candidate.Unit)
            .FirstOrDefault();
    }

    private static uint? FindUniqueAbilityId(Sc2GameDataCatalog gameData, string linkName)
    {
        var matches = gameData.FindAbilities(linkName)
            .Where(candidate => string.Equals(candidate.LinkName, linkName, StringComparison.OrdinalIgnoreCase))
            .Select(candidate => candidate.AbilityId)
            .Distinct()
            .ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static bool IsHealableBiological(string kind) => kind is not null &&
        (kind.Equals("Marine", StringComparison.OrdinalIgnoreCase) ||
         kind.Equals("Marauder", StringComparison.OrdinalIgnoreCase) ||
         kind.Equals("Reaper", StringComparison.OrdinalIgnoreCase) ||
         kind.Equals("Ghost", StringComparison.OrdinalIgnoreCase));

    private static bool IsTransportableGroundUnit(string kind) =>
        IsHealableBiological(kind) ||
        kind.Equals("SCV", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Hellbat", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("WidowMine", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Cyclone", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Thor", StringComparison.OrdinalIgnoreCase);

    private static bool IsHighValueGroundUnit(string kind) =>
        kind.Equals("SiegeTank", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("SiegeTankSieged", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Cyclone", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Thor", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Ghost", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Marauder", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("WidowMine", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Hellbat", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Reaper", StringComparison.OrdinalIgnoreCase);

    private static bool IsEscortCandidate(string kind) =>
        IsTransportableBiological(kind) ||
        kind.Equals("SiegeTank", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("SiegeTankSieged", StringComparison.OrdinalIgnoreCase);

    private static bool IsTownHall(string kind) =>
        kind.Equals("CommandCenter", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("OrbitalCommand", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("PlanetaryFortress", StringComparison.OrdinalIgnoreCase);

    private static bool HasMatchingPositionOrder(
        UnitObservationFacts unit,
        uint? abilityId,
        float x,
        float y) =>
        abilityId is uint move && unit.Orders.Any(order =>
            order.AbilityId == move &&
            order.TargetPositionX.HasValue && order.TargetPositionY.HasValue &&
            DistanceSquared(order.TargetPositionX.Value, order.TargetPositionY.Value, x, y) <= 9f);

    private static SC2APIProtocol.Action PositionCommand(ulong unitTag, uint? abilityId, float x, float y)
    {
        if (abilityId is not > 0)
            return new SC2APIProtocol.Action();
        var command = new ActionRawUnitCommand
        {
            AbilityId = checked((int)abilityId.Value),
            TargetWorldSpacePos = new Point2D { X = x, Y = y },
            QueueCommand = false
        };
        command.UnitTags.Add(unitTag);
        return new SC2APIProtocol.Action { ActionRaw = new ActionRaw { UnitCommand = command } };
    }

    private static SC2APIProtocol.Action UnitCommand(ulong unitTag, uint abilityId) =>
        new()
        {
            ActionRaw = new ActionRaw
            {
                UnitCommand = new ActionRawUnitCommand
                {
                    AbilityId = checked((int)abilityId),
                    UnitTags = { unitTag },
                    QueueCommand = false
                }
            }
        };

    private static SC2APIProtocol.Action UnitTargetCommand(ulong unitTag, uint abilityId, ulong targetTag) =>
        new()
        {
            ActionRaw = new ActionRaw
            {
                UnitCommand = new ActionRawUnitCommand
                {
                    AbilityId = checked((int)abilityId),
                    UnitTags = { unitTag },
                    TargetUnitTag = targetTag,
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
