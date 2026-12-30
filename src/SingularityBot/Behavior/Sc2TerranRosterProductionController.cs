#nullable enable annotations

using SC2APIProtocol;
using SingularityBot.Observation;

namespace SingularityBot.Behavior;

/// <summary>
/// Fills the non-Marine Terran roster from completed idle production halls.
/// Marines remain owned by the dedicated mass-production controllers; this
/// scheduler admits one specialist production order per frame and waits for
/// observed order/unit evidence before retrying.
/// </summary>
public sealed class Sc2TerranRosterProductionController
{
    private sealed record UnitPlan(
        string UnitKind,
        string ProducerKind,
        bool RequiresTechLab,
        string[] Prerequisites);

    private static readonly UnitPlan[] Plans =
    [
        new("Reaper", "Barracks", false, ["Barracks"]),
        new("Marauder", "Barracks", true, ["Barracks"]),
        new("Ghost", "Barracks", true, ["Barracks", "GhostAcademy"]),
        new("Hellion", "Factory", false, ["Factory"]),
        new("WidowMine", "Factory", false, ["Factory"]),
        new("SiegeTank", "Factory", true, ["Factory"]),
        new("Cyclone", "Factory", true, ["Factory"]),
        new("Thor", "Factory", true, ["Factory", "Armory"]),
        new("VikingFighter", "Starport", false, ["Starport"]),
        new("Liberator", "Starport", false, ["Starport"]),
        new("Banshee", "Starport", true, ["Starport"]),
        new("Raven", "Starport", true, ["Starport"]),
        new("Battlecruiser", "Starport", true, ["Starport", "FusionCore"])
    ];

    private readonly Dictionary<ulong, (uint AbilityId, uint GameLoop, string UnitKind, int CountAtSubmit)> _pending = new();

    public string LastDecision { get; private set; } = "idle";

    public void Reset()
    {
        _pending.Clear();
        LastDecision = "reset";
    }

    public SC2APIProtocol.Action? TryCreateAction(
        NormalizedObservation observation,
        ResponseObservation rawObservation,
        Sc2GameDataCatalog gameData,
        uint reservedMinerals = 0,
        IReadOnlySet<ulong>? unavailableProducerTags = null)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(gameData);
        LastDecision = "no-specialist-production-needed";

        var rawUnits = rawObservation?.Observation?.RawData?.Units;
        var rawByTag = rawUnits?.Where(unit => unit.Tag != 0).ToDictionary(unit => unit.Tag)
            ?? new Dictionary<ulong, SC2APIProtocol.Unit>();
        var visibleSelf = observation.Units.Where(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            !observation.DeadUnitTags.Contains(unit.Tag)).ToArray();

        unavailableProducerTags ??= new HashSet<ulong>();
        foreach (var producer in visibleSelf.Where(unit =>
                     !unavailableProducerTags.Contains(unit.Tag) &&
                     unit.BuildProgress >= 1f && unit.HasPosition &&
                     (unit.UnitKind.Equals("Barracks", StringComparison.OrdinalIgnoreCase) ||
                      unit.UnitKind.Equals("Factory", StringComparison.OrdinalIgnoreCase) ||
                      unit.UnitKind.Equals("Starport", StringComparison.OrdinalIgnoreCase)))
                 .OrderBy(unit => ProducerPriority(unit.UnitKind))
                 .ThenBy(unit => unit.Tag))
        {
            if (_pending.TryGetValue(producer.Tag, out var pending))
            {
                var orderObserved = producer.Orders.Any(order => order.AbilityId == pending.AbilityId);
                var unitObserved = CountUnit(observation, pending.UnitKind) > pending.CountAtSubmit;
                if (orderObserved || unitObserved)
                {
                    _pending.Remove(producer.Tag);
                    LastDecision = $"{producer.UnitKind}:production-evidence-observed;unit={pending.UnitKind}";
                    continue;
                }
                if (observation.GameLoop <= pending.GameLoop + 8)
                {
                    LastDecision = $"{producer.UnitKind}:awaiting-{pending.UnitKind}-production-evidence";
                    continue;
                }
                _pending.Remove(producer.Tag);
            }

            if (producer.HasOrders)
                continue;
            if (!rawByTag.TryGetValue(producer.Tag, out var rawProducer))
                continue;

            var hasTechLab = rawProducer.AddOnTag != 0 &&
                observation.Units.Any(unit => unit.Tag == rawProducer.AddOnTag &&
                    unit.IsLiveVisible &&
                    unit.UnitKind.Contains("TechLab", StringComparison.OrdinalIgnoreCase));
            var plan = Plans.FirstOrDefault(candidate =>
                candidate.ProducerKind.Equals(producer.UnitKind, StringComparison.OrdinalIgnoreCase) &&
                (!candidate.RequiresTechLab || hasTechLab) &&
                candidate.Prerequisites.All(prerequisite => HasCompletedStructure(observation, prerequisite)) &&
                CountUnit(observation, candidate.UnitKind) == 0);
            if (plan is null)
                continue;

            if (!gameData.TryGetUniqueUnit(plan.UnitKind, out var unitFacts) ||
                unitFacts.AbilityId == 0)
            {
                LastDecision = $"{plan.UnitKind}:unit-game-data-unavailable";
                continue;
            }
            if (_pending.Values.Any(pendingUnit =>
                    pendingUnit.UnitKind.Equals(plan.UnitKind, StringComparison.OrdinalIgnoreCase)) ||
                observation.Units.Any(unit => unit.Alliance == UnitAlliance.Self &&
                    unit.Orders.Any(order => order.AbilityId == unitFacts.AbilityId)))
            {
                LastDecision = $"{plan.UnitKind}:production-order-already-observed-or-pending";
                continue;
            }
            if (observation.Minerals < unitFacts.MineralCost + reservedMinerals ||
                observation.Vespene < unitFacts.VespeneCost)
            {
                LastDecision = $"{plan.UnitKind}:waiting-for-resources";
                continue;
            }
            if (observation.FoodCap < observation.FoodUsed ||
                observation.FoodCap - observation.FoodUsed < unitFacts.FoodRequired)
            {
                LastDecision = $"{plan.UnitKind}:waiting-for-supply";
                continue;
            }

            var currentCount = CountUnit(observation, plan.UnitKind);
            _pending[producer.Tag] = (unitFacts.AbilityId, observation.GameLoop, plan.UnitKind, currentCount);
            LastDecision = $"submit-{plan.UnitKind};producer={producer.Tag};ability={unitFacts.AbilityId}";
            return UnitCommand(producer.Tag, unitFacts.AbilityId);
        }

        return null;
    }

    public void OnActionResult(SC2APIProtocol.Action action, ActionResult? result)
    {
        var command = action?.ActionRaw?.UnitCommand;
        if (command is null || command.UnitTags.Count == 0 || command.AbilityId <= 0)
            return;
        var producerTag = command.UnitTags[0];
        var abilityId = checked((uint)command.AbilityId);
        if (_pending.TryGetValue(producerTag, out var pending) &&
            pending.AbilityId == abilityId &&
            result != ActionResult.Success)
        {
            _pending.Remove(producerTag);
        }
        Console.WriteLine($"[TerranRoster] ACTION {(result == ActionResult.Success ? "ACCEPTED" : "REJECTED")}: producer={producerTag};ability={command.AbilityId};result={result}.");
    }

    private static int ProducerPriority(string kind) =>
        kind.Equals("Barracks", StringComparison.OrdinalIgnoreCase) ? 0 :
        kind.Equals("Factory", StringComparison.OrdinalIgnoreCase) ? 1 : 2;

    private static int CountUnit(NormalizedObservation observation, string kind)
    {
        var aliases = kind switch
        {
            "SiegeTank" => new[] { "SiegeTank", "SiegeTankSieged" },
            "VikingFighter" => new[] { "VikingFighter", "VikingAssault" },
            "Liberator" => new[] { "Liberator", "LiberatorAG" },
            _ => new[] { kind }
        };
        return observation.Units.Count(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            aliases.Contains(unit.UnitKind, StringComparer.OrdinalIgnoreCase) &&
            !observation.DeadUnitTags.Contains(unit.Tag));
    }

    private static bool HasCompletedStructure(NormalizedObservation observation, string kind) =>
        observation.Units.Any(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            unit.BuildProgress >= 1f &&
            unit.UnitKind.Equals(kind, StringComparison.OrdinalIgnoreCase) &&
            !observation.DeadUnitTags.Contains(unit.Tag));

    private static SC2APIProtocol.Action UnitCommand(ulong producerTag, uint abilityId) =>
        new()
        {
            ActionRaw = new ActionRaw
            {
                UnitCommand = new ActionRawUnitCommand
                {
                    AbilityId = checked((int)abilityId),
                    UnitTags = { producerTag },
                    QueueCommand = false
                }
            }
        };
}
