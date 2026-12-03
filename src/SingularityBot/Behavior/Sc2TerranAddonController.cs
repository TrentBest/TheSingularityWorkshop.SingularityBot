#nullable enable annotations

using SC2APIProtocol;
using SingularityBot.Observation;

namespace SingularityBot.Behavior;

/// <summary>
/// Adds the production attachments needed by the Terran kitchen-sink roster:
/// one Tech Lab on the first Barracks, Reactors on later Barracks, and Tech
/// Labs on Factory and Starport. Attachment state is read from raw AddOnTag
/// evidence; submitted orders are latched until attachment or timeout is seen.
/// </summary>
public sealed class Sc2TerranAddonController
{
    private const uint TechLabMinerals = 50;
    private const uint TechLabGas = 25;
    private const uint ReactorMinerals = 50;
    private const uint ReactorGas = 50;

    private readonly Dictionary<ulong, (uint GameLoop, string Kind)> _pending = new();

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
        uint reservedMinerals = 0)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(gameData);
        LastDecision = "no-addon-needed";

        var rawUnits = rawObservation?.Observation?.RawData?.Units;
        if (rawUnits is null)
        {
            LastDecision = "raw-unit-addon-evidence-unavailable";
            return null;
        }
        var rawByTag = rawUnits.Where(unit => unit.Tag != 0).ToDictionary(unit => unit.Tag);
        var barracks = observation.Units.Where(unit =>
                unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                unit.UnitKind.Equals("Barracks", StringComparison.OrdinalIgnoreCase) &&
                unit.BuildProgress >= 1f && !observation.DeadUnitTags.Contains(unit.Tag))
            .OrderBy(unit => unit.Tag).ToArray();
        var producers = barracks
            .Select((unit, index) => (Unit: unit, Addon: index == 0 ? "TechLab" : "Reactor"))
            .Concat(observation.Units.Where(unit =>
                    unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                    unit.BuildProgress >= 1f &&
                    (unit.UnitKind.Equals("Factory", StringComparison.OrdinalIgnoreCase) ||
                     unit.UnitKind.Equals("Starport", StringComparison.OrdinalIgnoreCase)) &&
                    !observation.DeadUnitTags.Contains(unit.Tag))
                .OrderBy(unit => unit.Tag)
                .Select(unit => (Unit: unit, Addon: "TechLab")))
            .ToArray();

        foreach (var producer in producers)
        {
            if (!rawByTag.TryGetValue(producer.Unit.Tag, out var rawProducer))
                continue;
            if (rawProducer.AddOnTag != 0)
            {
                _pending.Remove(producer.Unit.Tag);
                continue;
            }

            if (_pending.TryGetValue(producer.Unit.Tag, out var pending))
            {
                if (observation.GameLoop <= pending.GameLoop + 12)
                {
                    LastDecision = $"{producer.Unit.UnitKind}:awaiting-{pending.Kind}-attachment";
                    continue;
                }
                _pending.Remove(producer.Unit.Tag);
            }

            if (producer.Unit.HasOrders)
                continue;

            var abilityName = producer.Addon == "TechLab" ? "Build_TechLab" : "Build_Reactor";
            var abilityId = FindUniqueAbilityId(gameData, abilityName);
            if (abilityId is not uint resolved ||
                !gameData.TryGetAbility(resolved, out var ability) ||
                !ability.Available ||
                ability.Target is not (AbilityData.Types.Target.None or AbilityData.Types.Target.PointOrNone))
            {
                LastDecision = $"{producer.Unit.UnitKind}:{abilityName}-unavailable-or-ambiguous";
                continue;
            }

            var mineralCost = producer.Addon == "TechLab" ? TechLabMinerals : ReactorMinerals;
            var gasCost = producer.Addon == "TechLab" ? TechLabGas : ReactorGas;
            if (observation.Minerals < mineralCost + reservedMinerals || observation.Vespene < gasCost)
            {
                LastDecision = $"{producer.Unit.UnitKind}:waiting-for-{producer.Addon}-resources";
                continue;
            }

            _pending[producer.Unit.Tag] = (observation.GameLoop, producer.Addon);
            LastDecision = $"{producer.Unit.UnitKind}:submit-{producer.Addon};producer={producer.Unit.Tag}";
            return new SC2APIProtocol.Action
            {
                ActionRaw = new ActionRaw
                {
                    UnitCommand = new ActionRawUnitCommand
                    {
                        AbilityId = checked((int)resolved),
                        UnitTags = { producer.Unit.Tag },
                        QueueCommand = false
                    }
                }
            };
        }

        return null;
    }

    public void OnActionResult(SC2APIProtocol.Action action, ActionResult? result)
    {
        var command = action?.ActionRaw?.UnitCommand;
        if (command is null || command.UnitTags.Count == 0)
            return;
        var producerTag = command.UnitTags[0];
        if (result != ActionResult.Success)
            _pending.Remove(producerTag);
        Console.WriteLine($"[TerranAddon] ACTION {(result == ActionResult.Success ? "ACCEPTED" : "REJECTED")}: producer={producerTag};ability={command.AbilityId};result={result}.");
    }

    private static uint? FindUniqueAbilityId(Sc2GameDataCatalog gameData, string linkName)
    {
        var matches = gameData.FindAbilities(linkName)
            .Where(ability => string.Equals(ability.LinkName, linkName, StringComparison.OrdinalIgnoreCase))
            .Select(ability => ability.AbilityId)
            .Distinct()
            .ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }
}
