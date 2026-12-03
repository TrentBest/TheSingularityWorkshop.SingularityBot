#nullable enable annotations

using SC2APIProtocol;
using SingularityBot.Observation;

namespace SingularityBot.Behavior;

/// <summary>
/// Researches the Terran upgrade catalog from SC2 game data. The priority
/// sequence is infantry weapons, infantry armor, Barracks Tech Lab upgrades,
/// then the remaining supported Terran vehicle/ship/technology upgrades.
/// Completion is confirmed from RawObservation.Player.UpgradeIds.
/// </summary>
public sealed class Sc2TerranUpgradeResearchController
{
    private sealed record PendingResearch(ulong BuildingTag, uint AbilityId, uint StartedAtGameLoop, uint ExpectedDurationGameLoops);

    private readonly Dictionary<uint, PendingResearch> _pending = new();
    private IReadOnlyList<UpgradeData> _upgrades = Array.Empty<UpgradeData>();

    public string LastDecision { get; private set; } = "not-initialized";

    public void Initialize(ResponseData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _upgrades = data.Upgrades.ToArray();
        _pending.Clear();
        LastDecision = $"loaded-upgrades={_upgrades.Count}";
    }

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
        if (_upgrades.Count == 0)
        {
            LastDecision = "upgrade-game-data-unavailable";
            return null;
        }

        var raw = rawObservation?.Observation?.RawData;
        var completed = raw?.Player?.UpgradeIds.ToHashSet() ?? new HashSet<uint>();
        foreach (var upgradeId in completed)
            _pending.Remove(upgradeId);

        foreach (var upgrade in OrderedTerranUpgrades())
        {
            if (completed.Contains(upgrade.UpgradeId))
                continue;

            if (_pending.TryGetValue(upgrade.UpgradeId, out var pending))
            {
                var building = observation.Units.FirstOrDefault(unit => unit.Tag == pending.BuildingTag);
                var orderObserved = building?.Orders.Any(order => order.AbilityId == pending.AbilityId) == true;
                if (orderObserved ||
                    observation.GameLoop <= pending.StartedAtGameLoop + pending.ExpectedDurationGameLoops + 22)
                {
                    LastDecision = $"{upgrade.Name}:research-in-progress-or-awaiting-upgrade-evidence";
                    return null;
                }
                _pending.Remove(upgrade.UpgradeId);
            }

            if (upgrade.AbilityId == 0)
            {
                LastDecision = $"{upgrade.Name}:research-ability-unavailable";
                return null;
            }

            var producerKind = ResolveResearchBuilding(upgrade.Name);
            if (producerKind is null)
                continue;

            var normalizedUpgradeName = Normalize(upgrade.Name);
            if (Level(upgrade.Name) >= 2 &&
                (normalizedUpgradeName.Contains("infantryweapons", StringComparison.Ordinal) ||
                 normalizedUpgradeName.Contains("infantryarmor", StringComparison.Ordinal)) &&
                !HasCompletedStructure(observation, "Armory"))
            {
                LastDecision = $"{upgrade.Name}:waiting-for-armory-prerequisite";
                return null;
            }

            var producer = FindResearchProducer(
                observation, rawObservation, producerKind.Value.Kind, producerKind.Value.RequiresTechLab);
            if (producer is null)
            {
                LastDecision = $"{upgrade.Name}:waiting-for-{producerKind.Value.Kind}";
                return null;
            }

            if (producer.HasOrders)
            {
                LastDecision = $"{upgrade.Name}:research-building-busy";
                return null;
            }
            if (observation.Minerals < upgrade.MineralCost + reservedMinerals ||
                observation.Vespene < upgrade.VespeneCost)
            {
                LastDecision = $"{upgrade.Name}:waiting-for-research-resources";
                return null;
            }

            var duration = upgrade.ResearchTime > 0
                ? checked((uint)Math.Ceiling(upgrade.ResearchTime * 22.4))
                : 600u;
            _pending[upgrade.UpgradeId] = new PendingResearch(
                producer.Tag, upgrade.AbilityId, observation.GameLoop, duration);
            LastDecision = $"submit-{upgrade.Name};building={producer.Tag};ability={upgrade.AbilityId};cost={upgrade.MineralCost}/{upgrade.VespeneCost}";
            return UnitCommand(producer.Tag, upgrade.AbilityId);
        }

        LastDecision = "all-supported-terran-upgrades-observed-complete";
        return null;
    }

    public void OnActionResult(SC2APIProtocol.Action action, ActionResult? result)
    {
        var command = action?.ActionRaw?.UnitCommand;
        if (command is null || command.UnitTags.Count == 0)
            return;
        var upgrade = _pending.FirstOrDefault(pair =>
            pair.Value.BuildingTag == command.UnitTags[0] &&
            pair.Value.AbilityId == (uint)command.AbilityId);
        if (upgrade.Key == 0 || command.AbilityId <= 0)
            return;
        if (result != ActionResult.Success)
        {
            _pending.Remove(upgrade.Key);
            Console.WriteLine($"[TerranUpgrade] ACTION REJECTED: upgradeId={upgrade.Key};ability={command.AbilityId};result={result}.");
        }
        else
        {
            Console.WriteLine($"[TerranUpgrade] ACTION ACCEPTED: upgradeId={upgrade.Key};ability={command.AbilityId}.");
        }
    }

    private IEnumerable<UpgradeData> OrderedTerranUpgrades() =>
        _upgrades.Where(upgrade => upgrade.UpgradeId != 0 && upgrade.AbilityId != 0 &&
                ResolveResearchBuilding(upgrade.Name) is not null)
            .OrderBy(upgrade => Priority(upgrade.Name))
            .ThenBy(upgrade => Level(upgrade.Name))
            .ThenBy(upgrade => upgrade.Name, StringComparer.OrdinalIgnoreCase);

    private static bool IsTerranUpgrade(string name)
    {
        var normalized = Normalize(name);
        return normalized.Contains("terran", StringComparison.Ordinal) ||
               normalized is "stimpack" or "combatshield" or "concussiveshells" or
                   "personalcloaking" or "enhancedshockwaves" or
                   "cloakingfield" or "hyperflightrotors" or "smartservos" or
                   "drillingclaws" or "infernalpreigniter" or "yamatocannon" or "behemothreactor" or "advancedballistics" or
                   "corvidreactor" or "rapidreignitionsystem" or "caduceusreactor" or "moebiusreactor" or
                   "battlecruiserweaponrefit" or "cyclonelockonrangeupgrade";
    }

    private static int Priority(string name)
    {
        var normalized = Normalize(name);
        if (normalized.Contains("infantryweapons", StringComparison.Ordinal)) return 0;
        if (normalized.Contains("infantryarmor", StringComparison.Ordinal)) return 1;
        if (normalized.Contains("stimpack", StringComparison.Ordinal)) return 2;
        if (normalized.Contains("combatshield", StringComparison.Ordinal)) return 3;
        if (normalized.Contains("concussiveshells", StringComparison.Ordinal)) return 4;
        if (normalized.Contains("vehicleweapons", StringComparison.Ordinal)) return 5;
        if (normalized.Contains("vehicleandshipplating", StringComparison.Ordinal)) return 6;
        if (normalized.Contains("shipweapons", StringComparison.Ordinal)) return 7;
        return 8;
    }

    private static int Level(string name)
    {
        for (var level = 3; level >= 1; level--)
            if (name.Contains(level.ToString(), StringComparison.Ordinal))
                return level;
        return 0;
    }

    private static (string Kind, bool RequiresTechLab)? ResolveResearchBuilding(string name)
    {
        var normalized = Normalize(name);
        if (normalized.Contains("infantryweapons", StringComparison.Ordinal) ||
            normalized.Contains("infantryarmor", StringComparison.Ordinal) ||
            normalized.Contains("buildingarmor", StringComparison.Ordinal) ||
            normalized.Contains("hisecautotracking", StringComparison.Ordinal) ||
            normalized.Contains("neosteelframe", StringComparison.Ordinal))
            return ("EngineeringBay", false);
        if (normalized.Contains("vehicleweapons", StringComparison.Ordinal) ||
            normalized.Contains("shipweapons", StringComparison.Ordinal) ||
            normalized.Contains("vehicleandshipplating", StringComparison.Ordinal))
            return ("Armory", false);
        if (normalized.Contains("stimpack", StringComparison.Ordinal) ||
            normalized.Contains("combatshield", StringComparison.Ordinal) ||
            normalized.Contains("concussiveshells", StringComparison.Ordinal))
            return ("Barracks", true);
        if (normalized.Contains("ghost", StringComparison.Ordinal) ||
            normalized.Contains("personalcloaking", StringComparison.Ordinal) ||
            normalized.Contains("enhancedshockwaves", StringComparison.Ordinal) ||
            normalized.Contains("moebiusreactor", StringComparison.Ordinal))
            return ("GhostAcademy", false);
        if (normalized.Contains("smartservos", StringComparison.Ordinal) ||
            normalized.Contains("drillingclaws", StringComparison.Ordinal) ||
            normalized.Contains("infernalpreigniter", StringComparison.Ordinal) ||
            normalized.Contains("cyclonelockonrange", StringComparison.Ordinal))
            return ("Factory", true);
        if (normalized.Contains("banshee", StringComparison.Ordinal) ||
            normalized.Contains("cloakingfield", StringComparison.Ordinal) ||
            normalized.Contains("hyperflightrotors", StringComparison.Ordinal) ||
            normalized.Contains("raven", StringComparison.Ordinal) ||
            normalized.Contains("corvidreactor", StringComparison.Ordinal) ||
            normalized.Contains("rapidreignitionsystem", StringComparison.Ordinal) ||
            normalized.Contains("caduceusreactor", StringComparison.Ordinal))
            return ("Starport", true);
        if (normalized.Contains("yamatocannon", StringComparison.Ordinal) ||
            normalized.Contains("behemothreactor", StringComparison.Ordinal) ||
            normalized.Contains("advancedballistics", StringComparison.Ordinal) ||
            normalized.Contains("battlecruiserweaponrefit", StringComparison.Ordinal))
            return ("FusionCore", false);
        return null;
    }

    private static bool HasCompletedStructure(NormalizedObservation observation, string kind) =>
        observation.Units.Any(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            unit.BuildProgress >= 1f &&
            unit.UnitKind.Equals(kind, StringComparison.OrdinalIgnoreCase) &&
            !observation.DeadUnitTags.Contains(unit.Tag));

    private static UnitObservationFacts? FindResearchProducer(
        NormalizedObservation observation,
        ResponseObservation rawObservation,
        string producerKind,
        bool requiresTechLab)
    {
        var candidates = observation.Units.Where(unit =>
                unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
                unit.BuildProgress >= 1f &&
                unit.UnitKind.Equals(producerKind, StringComparison.OrdinalIgnoreCase) &&
                !observation.DeadUnitTags.Contains(unit.Tag))
            .OrderBy(unit => unit.Tag).ToArray();
        if (!requiresTechLab)
            return candidates.FirstOrDefault(unit => !unit.HasOrders);

        var rawByTag = rawObservation?.Observation?.RawData?.Units
            .Where(unit => unit.Tag != 0).ToDictionary(unit => unit.Tag)
            ?? new Dictionary<ulong, SC2APIProtocol.Unit>();
        return candidates.FirstOrDefault(unit =>
        {
            if (unit.HasOrders || !rawByTag.TryGetValue(unit.Tag, out var rawProducer) ||
                rawProducer.AddOnTag == 0)
                return false;
            return observation.Units.Any(addon => addon.Tag == rawProducer.AddOnTag &&
                addon.IsLiveVisible && addon.UnitKind.Contains("TechLab", StringComparison.OrdinalIgnoreCase));
        });
    }

    private static string Normalize(string name) =>
        new(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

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
