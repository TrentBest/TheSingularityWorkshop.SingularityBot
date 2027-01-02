using SC2APIProtocol;

namespace SingularityBot.Behavior;

/// <summary>
/// Immutable lookup tables derived from the authoritative SC2 game-data response.
/// No unit, buff, or ability identifiers are guessed or hard-coded.
/// </summary>
public sealed class Sc2GameDataCatalog
{
    private Sc2GameDataCatalog(
        IReadOnlyDictionary<uint, Sc2UnitFacts> unitsById,
        IReadOnlyDictionary<uint, string> unitNames,
        IReadOnlyDictionary<uint, string> buffNames,
        IReadOnlyDictionary<uint, Sc2AbilityFacts> abilitiesById,
        IReadOnlyDictionary<uint, IReadOnlyList<Sc2WeaponFacts>> weaponsByUnitType,
        uint? smartAbilityId,
        uint? scvTrainAbilityId,
        uint scvMineralCost,
        float scvFoodRequired,
        uint? moveAbilityId,
        uint? attackAbilityId,
        uint? stopAbilityId,
        uint? supplyDepotBuildAbilityId,
        uint supplyDepotMineralCost,
        uint? barracksBuildAbilityId,
        uint barracksMineralCost,
        uint? marineTrainAbilityId,
        uint marineMineralCost,
        float marineFoodRequired,
        uint? sprayAbilityId,
        uint? generateCreepAbilityId,
        uint? rallyWorkersAbilityId,
        uint? orbitalUpgradeAbilityId,
        uint orbitalUpgradeMineralCost,
        uint? muleCallDownAbilityId,
        uint? commandCenterBuildAbilityId,
        uint commandCenterMineralCost,
        uint? refineryBuildAbilityId,
        uint refineryMineralCost)
    {
        UnitsById = unitsById;
        UnitNames = unitNames;
        BuffNames = buffNames;
        AbilitiesById = abilitiesById;
        WeaponsByUnitType = weaponsByUnitType;
        SmartAbilityId = smartAbilityId;
        ScvTrainAbilityId = scvTrainAbilityId;
        ScvMineralCost = scvMineralCost;
        ScvFoodRequired = scvFoodRequired;
        MoveAbilityId = moveAbilityId;
        AttackAbilityId = attackAbilityId;
        StopAbilityId = stopAbilityId;
        SupplyDepotBuildAbilityId = supplyDepotBuildAbilityId;
        SupplyDepotMineralCost = supplyDepotMineralCost;
        BarracksBuildAbilityId = barracksBuildAbilityId;
        BarracksMineralCost = barracksMineralCost;
        MarineTrainAbilityId = marineTrainAbilityId;
        MarineMineralCost = marineMineralCost;
        MarineFoodRequired = marineFoodRequired;
        SprayAbilityId = sprayAbilityId;
        GenerateCreepAbilityId = generateCreepAbilityId;
        RallyWorkersAbilityId = rallyWorkersAbilityId;
        OrbitalUpgradeAbilityId = orbitalUpgradeAbilityId;
        OrbitalUpgradeMineralCost = orbitalUpgradeMineralCost;
        MuleCallDownAbilityId = muleCallDownAbilityId;
        CommandCenterBuildAbilityId = commandCenterBuildAbilityId;
        CommandCenterMineralCost = commandCenterMineralCost;
        RefineryBuildAbilityId = refineryBuildAbilityId;
        RefineryMineralCost = refineryMineralCost;
    }

    /// <summary>All unit-type facts supplied by the match's authoritative ResponseData.</summary>
    public IReadOnlyDictionary<uint, Sc2UnitFacts> UnitsById { get; }
    /// <summary>Unit type IDs whose authoritative game data includes the Structure attribute.</summary>
    public IReadOnlySet<uint> StructureUnitTypeIds => UnitsById.Values
        .Where(unit => unit.IsStructure)
        .Select(unit => unit.UnitId)
        .ToHashSet();
    public IReadOnlyDictionary<uint, string> UnitNames { get; }

    public IReadOnlyList<Sc2UnitFacts> FindUnits(string name) =>
        UnitsById.Values
            .Where(unit => string.Equals(unit.Name, name, StringComparison.OrdinalIgnoreCase))
            .OrderBy(unit => unit.UnitId)
            .ToArray();

    public bool TryGetUniqueUnit(string name, out Sc2UnitFacts unit)
    {
        var matches = FindUnits(name);
        if (matches.Count == 1)
        {
            unit = matches[0];
            return true;
        }

        unit = null;
        return false;
    }
    public IReadOnlyDictionary<uint, string> BuffNames { get; }
    /// <summary>All non-zero abilities supplied by the match's authoritative ResponseData.</summary>
    public IReadOnlyDictionary<uint, Sc2AbilityFacts> AbilitiesById { get; }
    public IReadOnlyDictionary<uint, IReadOnlyList<Sc2WeaponFacts>> WeaponsByUnitType { get; }
    public bool TryGetAbility(uint abilityId, out Sc2AbilityFacts ability) =>
        AbilitiesById.TryGetValue(abilityId, out ability);
    public IReadOnlyList<Sc2AbilityFacts> FindAbilities(string name) =>
        AbilitiesById.Values
            .Where(ability =>
                string.Equals(ability.LinkName, name, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ability.ButtonName, name, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ability.FriendlyName, name, StringComparison.OrdinalIgnoreCase))
            .OrderBy(ability => ability.AbilityId)
            .ToArray();
    public uint? SmartAbilityId { get; }
    public uint? ScvTrainAbilityId { get; }
    public uint ScvMineralCost { get; }
    public float ScvFoodRequired { get; }
    public uint? MoveAbilityId { get; }
    public uint? AttackAbilityId { get; }
    public uint? StopAbilityId { get; }
    public uint? SupplyDepotBuildAbilityId { get; }
    public uint SupplyDepotMineralCost { get; }
    public uint? BarracksBuildAbilityId { get; }
    public uint BarracksMineralCost { get; }
    public uint? MarineTrainAbilityId { get; }
    public uint MarineMineralCost { get; }
    public float MarineFoodRequired { get; }
    public uint? SprayAbilityId { get; }
    /// <summary>Primary Overlord GenerateCreep command, resolved only from authoritative match ResponseData.</summary>
    public uint? GenerateCreepAbilityId { get; }
    /// <summary>Queen Inject command, resolved only from the match's authoritative SC2 ResponseData.</summary>
    public uint? QueenInjectAbilityId => ResolveUniquePrimaryAbilityId("Effect_InjectLarva");
    /// <summary>Queen creep-tumor placement command, resolved only from the match's authoritative SC2 ResponseData.</summary>
    public uint? QueenCreepTumorAbilityId => ResolveUniquePrimaryAbilityId("Build_CreepTumor_Queen");
    /// <summary>Queen Inject timer buff, resolved by unique authoritative buff name.</summary>
    public uint? QueenInjectBuffId => ResolveUniqueBuffId("QueenSpawnLarvaTimer");
    public uint? RallyWorkersAbilityId { get; }
    public uint? OrbitalUpgradeAbilityId { get; }
    public uint OrbitalUpgradeMineralCost { get; }
    public uint? MuleCallDownAbilityId { get; }
    public uint? CommandCenterBuildAbilityId { get; }
    public uint CommandCenterMineralCost { get; }
    /// <summary>Build ability and mineral cost sourced from the match's Refinery UnitTypeData.</summary>
    public uint? RefineryBuildAbilityId { get; }
    public uint RefineryMineralCost { get; }
    /// <summary>Command Center lift-off ability, resolved only when match data identifies it uniquely.</summary>
    public uint? LiftOffAbilityId => ResolveUniqueAbilityId("LiftOff");

    /// <summary>Command Center landing ability, resolved only when match data identifies it uniquely.</summary>
    public uint? LandAbilityId => ResolveUniqueAbilityId("Land");
    
    /// <summary>
    /// Resolves a primary SC2 command by its canonical name or display name.
    /// SC2 data frequently exposes a command under a short LinkName while its
    /// FriendlyName carries the semantic command name (for example SpawnLarva
    /// / Effect InjectLarva).
    /// </summary>
    public uint? ResolveUniqueBuffId(params string[] names)
    {
        foreach (var name in names)
        {
            var normalized = NormalizeAbilityName(name);
            var candidates = BuffNames
                .Where(pair => NormalizeAbilityName(pair.Value) == normalized)
                .Select(pair => pair.Key)
                .Distinct()
                .ToArray();
            if (candidates.Length == 0)
                continue;
            return candidates.Length == 1 ? candidates[0] : null;
        }
        return null;
    }

    public uint? ResolveUniquePrimaryAbilityId(params string[] names)
    {
        foreach (var name in names)
        {
            var normalized = NormalizeAbilityName(name);
            if (normalized.Length == 0)
                continue;

            var candidates = AbilitiesById.Values
                .Where(ability => ability.LinkIndex == 0 &&
                    (NormalizeAbilityName(ability.LinkName) == normalized ||
                     NormalizeAbilityName(ability.FriendlyName) == normalized ||
                     NormalizeAbilityName(ability.ButtonName) == normalized))
                .Select(ability => ability.AbilityId)
                .Where(id => id > 0)
                .Distinct()
                .ToArray();

            if (candidates.Length == 0)
                continue;
            return candidates.Length == 1 ? candidates[0] : null;
        }

        return null;
    }

    private static string NormalizeAbilityName(string value) =>
        new((value ?? string.Empty).Where(char.IsLetterOrDigit)
            .Select(char.ToUpperInvariant).ToArray());

    public uint? ResolveUniqueAbilityId(string linkName)
    {
        var matches = AbilitiesById.Values
            .Where(ability => string.Equals(ability.LinkName, linkName, StringComparison.OrdinalIgnoreCase))
            .Select(ability => ability.AbilityId)
            .Where(id => id > 0)
            .Distinct()
            .ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    public static Sc2GameDataCatalog Create(ResponseData data)
    {
        ArgumentNullException.ThrowIfNull(data);

        var unitsById = data.Units
            .Where(unit => unit.UnitId != 0 && !string.IsNullOrWhiteSpace(unit.Name))
            .GroupBy(unit => unit.UnitId)
            .ToDictionary(group => group.Key, group => Sc2UnitFacts.From(group.First()));
        var unitNames = unitsById.ToDictionary(pair => pair.Key, pair => pair.Value.Name);

        var weaponsByUnitType = data.Units
            .Where(unit => unit.UnitId != 0 && unit.Weapons.Count > 0)
            .GroupBy(unit => unit.UnitId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<Sc2WeaponFacts>)group.First().Weapons
                    .Where(weapon => weapon.Range > 0 && weapon.Speed > 0 && weapon.Damage > 0 && weapon.Attacks > 0)
                    .Select(weapon => new Sc2WeaponFacts(
                        weapon.Type,
                        weapon.Range,
                        weapon.Damage,
                        weapon.Attacks,
                        weapon.Speed))
                    .ToArray());

        var buffNames = data.Buffs
            .Where(buff => buff.BuffId != 0 && !string.IsNullOrWhiteSpace(buff.Name))
            .GroupBy(buff => buff.BuffId)
            .ToDictionary(group => group.Key, group => group.First().Name);

        var abilitiesById = data.Abilities
            .Where(ability => ability.AbilityId != 0)
            .GroupBy(ability => ability.AbilityId)
            .ToDictionary(group => group.Key, group => Sc2AbilityFacts.From(group.First()));

        var scv = data.Units.FirstOrDefault(unit =>
            string.Equals(unit.Name, "SCV", StringComparison.OrdinalIgnoreCase));
        var supplyDepot = data.Units.FirstOrDefault(unit =>
            string.Equals(unit.Name, "SupplyDepot", StringComparison.OrdinalIgnoreCase));
        var barracks = data.Units.FirstOrDefault(unit =>
            string.Equals(unit.Name, "Barracks", StringComparison.OrdinalIgnoreCase));
        var marine = data.Units.FirstOrDefault(unit =>
            string.Equals(unit.Name, "Marine", StringComparison.OrdinalIgnoreCase));
        var orbitalCommand = data.Units.FirstOrDefault(unit =>
            string.Equals(unit.Name, "OrbitalCommand", StringComparison.OrdinalIgnoreCase));
        var commandCenter = data.Units.FirstOrDefault(unit =>
            string.Equals(unit.Name, "CommandCenter", StringComparison.OrdinalIgnoreCase));
        var refinery = data.Units.FirstOrDefault(unit =>
            string.Equals(unit.Name, "Refinery", StringComparison.OrdinalIgnoreCase));

        // OrbitalCommand UnitTypeData reports the cumulative unit value
        // (Command Center + morph), not the incremental morph price. Derive
        // the morph cost from both authoritative unit entries and fail closed
        // when either value is missing or inconsistent.
        var orbitalUpgradeMineralCost =
            orbitalCommand is not null && commandCenter is not null &&
            orbitalCommand.MineralCost > commandCenter.MineralCost
                ? orbitalCommand.MineralCost - commandCenter.MineralCost
                : 0;

        return new Sc2GameDataCatalog(
            unitsById,
            unitNames,
            buffNames,
            abilitiesById,
            weaponsByUnitType,
            ResolveSmartAbility(data.Abilities),
            scv?.AbilityId is > 0 ? scv.AbilityId : null,
            scv?.MineralCost ?? 0,
            scv?.FoodRequired ?? 0,
            ResolveMoveAbility(data.Abilities),
            ResolveAttackAbility(data.Abilities),
            ResolveStopAbility(data.Abilities),
            supplyDepot?.AbilityId is > 0 ? supplyDepot.AbilityId : null,
            supplyDepot?.MineralCost ?? 0,
            barracks?.AbilityId is > 0 ? barracks.AbilityId : null,
            barracks?.MineralCost ?? 0,
            marine?.AbilityId is > 0 ? marine.AbilityId : null,
            marine?.MineralCost ?? 0,
            marine?.FoodRequired ?? 0,
            ResolveSprayAbility(data.Abilities),
            ResolveUniquePrimaryAbilityIdFrom(data.Abilities, "GenerateCreep"),
            ResolveAbility(data.Abilities, "Rally_Workers"),
            ResolvePreferredPrimaryAbility(data.Abilities, "UpgradeToOrbitalCommand", "UpgradeToOrbital"),
            orbitalUpgradeMineralCost,
            ResolvePreferredPrimaryAbility(data.Abilities, "CalldownMULE", "CallDownMULE"),
            commandCenter?.AbilityId is > 0 ? commandCenter.AbilityId : null,
            commandCenter?.MineralCost ?? 0,
            refinery?.AbilityId is > 0 ? refinery.AbilityId : null,
            refinery?.MineralCost ?? 0);
    }


    private static uint? ResolveSmartAbility(IEnumerable<AbilityData> abilities)
    {
        var candidates = abilities
            .Where(ability =>
                string.Equals(ability.LinkName, "Smart", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ability.ButtonName, "Smart", StringComparison.OrdinalIgnoreCase))
            .Select(ability => ability.AbilityId)
            .Where(id => id > 0)
            .Distinct()
            .ToArray();

        return candidates.Length == 1 ? candidates[0] : null;
    }

    private static uint? ResolveUniquePrimaryAbilityIdFrom(IEnumerable<AbilityData> abilities, string linkName)
    {
        var candidates = abilities
            .Where(ability => ability.AbilityId != 0 && ability.LinkIndex == 0 &&
                string.Equals(ability.LinkName, linkName, StringComparison.OrdinalIgnoreCase))
            .Select(ability => ability.AbilityId)
            .Distinct()
            .ToArray();
        return candidates.Length == 1 ? candidates[0] : null;
    }

    private static uint? ResolveSprayAbility(IEnumerable<AbilityData> abilities)
    {
        var candidates = abilities
            .Where(ability =>
                string.Equals(ability.LinkName, "Spray", StringComparison.OrdinalIgnoreCase) ||
                ability.LinkName.EndsWith("_Spray", StringComparison.OrdinalIgnoreCase))
            .Select(ability => ability.AbilityId)
            .Where(id => id > 0)
            .Distinct()
            .ToArray();

        return candidates.Length == 1 ? candidates[0] : null;
    }

    private static uint? ResolveMoveAbility(IEnumerable<AbilityData> abilities)
    {
        // SC2 exposes several lowercase "move" variants (patrol, hold-position,
        // acquire-move, and turn). LinkIndex=0 identifies the generic player command.
        var genericMove = abilities
            .Where(ability => ability.AbilityId != 0 &&
                string.Equals(ability.LinkName, "move", StringComparison.OrdinalIgnoreCase) &&
                ability.LinkIndex == 0)
            .Select(ability => ability.AbilityId)
            .Distinct()
            .ToArray();

        if (genericMove.Length == 1)
            return genericMove[0];

        return ResolveAbility(abilities, "GeneralMove", "Move_Move");
    }

    private static uint? ResolveAttackAbility(IEnumerable<AbilityData> abilities)
    {
        var candidates = abilities
            .Where(ability => ability.AbilityId != 0 &&
                string.Equals(ability.LinkName, "Attack", StringComparison.OrdinalIgnoreCase) &&
                ability.LinkIndex == 0)
            .Select(ability => ability.AbilityId)
            .Distinct()
            .ToArray();
        return candidates.Length == 1 ? candidates[0] : null;
    }

    private static uint? ResolveStopAbility(IEnumerable<AbilityData> abilities)
    {
        // SC2 exposes several lowercase "stop" button variants (including
        // emotes and a unit-targeted variant). The generic Stop command is
        // the distinct, case-sensitive LinkName "Stop" that remaps none.
        var candidates = abilities
            .Where(ability => ability.AbilityId != 0 &&
                string.Equals(ability.LinkName, "Stop", StringComparison.Ordinal))
            .Select(ability => ability.AbilityId)
            .Distinct()
            .ToArray();

        return candidates.Length == 1 ? candidates[0] : null;
    }

    private static uint? ResolvePreferredAbility(
        IEnumerable<AbilityData> abilities,
        params string[] linkNames)
    {
        // Prefer the canonical SC2 link name over compatibility aliases.
        // Merging aliases can produce a false ambiguity when ResponseData
        // contains both names with different IDs, disabling a valid morph.
        foreach (var linkName in linkNames)
        {
            var candidates = abilities
                .Where(ability => ability.AbilityId != 0 &&
                    string.Equals(ability.LinkName, linkName, StringComparison.OrdinalIgnoreCase))
                .Select(ability => ability.AbilityId)
                .Distinct()
                .ToArray();

            if (candidates.Length == 0)
                continue;

            return candidates.Length == 1 ? candidates[0] : null;
        }

        return null;
    }

    private static uint? ResolvePreferredPrimaryAbility(
        IEnumerable<AbilityData> abilities,
        params string[] linkNames)
    {
        // SC2 ResponseData includes command variants sharing a LinkName. Only
        // LinkIndex=0 is the primary command; indexed entries are cancel or
        // alternate-button variants and must not make the primary ambiguous.
        foreach (var linkName in linkNames)
        {
            var candidates = abilities
                .Where(ability => ability.AbilityId != 0 &&
                    ability.LinkIndex == 0 &&
                    string.Equals(ability.LinkName, linkName, StringComparison.OrdinalIgnoreCase))
                .Select(ability => ability.AbilityId)
                .Distinct()
                .ToArray();

            if (candidates.Length == 0)
                continue;

            return candidates.Length == 1 ? candidates[0] : null;
        }

        return null;
    }

    private static uint? ResolveAbility(
        IEnumerable<AbilityData> abilities,
        params string[] linkNames)
    {
        var names = new HashSet<string>(linkNames, StringComparer.OrdinalIgnoreCase);
        var candidates = abilities
            .Where(ability => ability.AbilityId != 0 && names.Contains(ability.LinkName))
            .Select(ability => ability.AbilityId)
            .Distinct()
            .ToArray();

        return candidates.Length == 1 ? candidates[0] : null;
    }
}


/// <summary>
/// Immutable subset of SC2 AbilityData needed to validate and construct raw
/// commands. Values originate only from ResponseData supplied to OnStart.
/// </summary>
public sealed record Sc2AbilityFacts(
    uint AbilityId,
    string LinkName,
    uint LinkIndex,
    string ButtonName,
    string FriendlyName,
    uint RemapsToAbilityId,
    bool Available,
    AbilityData.Types.Target Target,
    bool IsBuilding,
    bool IsInstantPlacement,
    float FootprintRadius,
    float CastRange)
{
    internal static Sc2AbilityFacts From(AbilityData ability) => new(
        ability.AbilityId,
        ability.LinkName ?? string.Empty,
        ability.LinkIndex,
        ability.ButtonName ?? string.Empty,
        ability.FriendlyName ?? string.Empty,
        ability.RemapsToAbilityId,
        ability.Available,
        ability.Target,
        ability.IsBuilding,
        ability.IsInstantPlacement,
        ability.FootprintRadius,
        ability.CastRange);
}


/// <summary>Weapon facts copied directly from SC2 ResponseData.</summary>
public sealed record Sc2WeaponFacts(
    Weapon.Types.TargetType TargetType,
    float Range,
    float Damage,
    uint Attacks,
    float AttackPeriodSeconds)
{
    public float DamagePerSecond => Damage * Attacks / AttackPeriodSeconds;
}


/// <summary>Immutable unit type facts copied from the match's authoritative ResponseData.</summary>
public sealed record Sc2UnitFacts(
    uint UnitId,
    string Name,
    uint AbilityId,
    uint MineralCost,
    uint VespeneCost,
    float FoodRequired,
    float FoodProvided)
{
    /// <summary>
    /// Authoritative SC2 UnitTypeData build_time value in game loops.
    /// Preserve the protocol value without converting it to seconds.
    /// </summary>
    public float BuildTimeGameLoops { get; init; }

    /// <summary>Authoritative SC2 movement speed in world units per game second.</summary>
    public float MovementSpeed { get; init; }

    /// <summary>Whether authoritative ResponseData marks this unit type as a structure.</summary>
    public bool IsStructure { get; init; }

    internal static Sc2UnitFacts From(UnitTypeData unit) => new(
        unit.UnitId,
        unit.Name ?? string.Empty,
        unit.AbilityId,
        unit.MineralCost,
        unit.VespeneCost,
        unit.FoodRequired,
        unit.FoodProvided)
    {
        BuildTimeGameLoops = unit.BuildTime,
        MovementSpeed = unit.MovementSpeed,
        IsStructure = unit.Attributes.Contains(SC2APIProtocol.Attribute.Structure)
    };
}
