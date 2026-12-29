namespace SingularityBot.Behavior;

/// <summary>A reusable FSM capability and its scheduled processing group.</summary>
public sealed record UnitCapabilityDefinition(string FsmName, string ProcessingGroup);

/// <summary>Compiled composition data, not a unit-specific runtime class.</summary>
public sealed record UnitDefinition(string UnitKind, IReadOnlyList<UnitCapabilityDefinition> Capabilities);

/// <summary>
/// Initial compiled unit compositions. Each capability definition is shared;
/// each unit receives its own FSM_API instance bound to its own context.
/// </summary>
public static class UnitDefinitions
{
    private static UnitCapabilityDefinition Capability(string fsm, string group) => new(fsm, group);

    private static UnitCapabilityDefinition[] MobileCore(bool canTakeScoutJobs = true) =>
    [
        Capability(UnitBehaviorCatalog.MoveTowardsFsm, UnitBehaviorCatalog.LowDpsProcessingGroup),
        Capability(UnitBehaviorCatalog.MoveAwayFsm, UnitBehaviorCatalog.LowDpsProcessingGroup),
        Capability(UnitBehaviorCatalog.FollowFsm, UnitBehaviorCatalog.LowDpsProcessingGroup),
        Capability(UnitBehaviorCatalog.PatrolFsm, UnitBehaviorCatalog.LowDpsProcessingGroup),
        Capability(UnitBehaviorCatalog.FlankLeftFsm, UnitBehaviorCatalog.LowDpsProcessingGroup),
        Capability(UnitBehaviorCatalog.FlankRightFsm, UnitBehaviorCatalog.LowDpsProcessingGroup),
        Capability(UnitBehaviorCatalog.AttackTargetFsm, UnitBehaviorCatalog.HighDpsProcessingGroup),
        Capability(UnitBehaviorCatalog.GoalActionFsm, UnitBehaviorCatalog.GoalActionProcessingGroup),
        .. (canTakeScoutJobs
            ? new[] { Capability(UnitBehaviorCatalog.ScoutSectorFsm, UnitBehaviorCatalog.LowDpsProcessingGroup) }
            : Array.Empty<UnitCapabilityDefinition>()),
        Capability(UnitBehaviorCatalog.StutterStepFsm, UnitBehaviorCatalog.HighDpsProcessingGroup),
        Capability(UnitBehaviorCatalog.CombatFsm, UnitBehaviorCatalog.HighDpsProcessingGroup)
    ];

    public static readonly UnitDefinition SCV = new(
        "SCV",
        [.. MobileCore(),
            Capability(UnitBehaviorCatalog.WorkerFsm, UnitBehaviorCatalog.MiningProcessingGroup),
            Capability(UnitBehaviorCatalog.ConstructionFsm, UnitBehaviorCatalog.ConstructionProcessingGroup),
            Capability(UnitBehaviorCatalog.RepairFsm, UnitBehaviorCatalog.RepairProcessingGroup)]);

    public static readonly UnitDefinition Probe = new(
        "Probe",
        [.. MobileCore(), Capability(UnitBehaviorCatalog.WorkerFsm, UnitBehaviorCatalog.MiningProcessingGroup)]);

    public static readonly UnitDefinition Drone = new(
        "Drone",
        [.. MobileCore(), Capability(UnitBehaviorCatalog.WorkerFsm, UnitBehaviorCatalog.MiningProcessingGroup)]);

    public static readonly UnitDefinition Zealot = new("Zealot", MobileCore());
    public static readonly UnitDefinition Marine = new("Marine", MobileCore());
    public static readonly UnitDefinition Marauder = new("Marauder", MobileCore());
    public static readonly UnitDefinition Zergling = new("Zergling", MobileCore());

    public static readonly UnitDefinition Reaper = new("Reaper", MobileCore());
    public static readonly UnitDefinition Ghost = new("Ghost", MobileCore());
    public static readonly UnitDefinition Hellion = new("Hellion", MobileCore());
    public static readonly UnitDefinition Hellbat = new("Hellbat", MobileCore());
    public static readonly UnitDefinition WidowMine = new("WidowMine", MobileCore());
    public static readonly UnitDefinition SiegeTank = new("SiegeTank", MobileCore(canTakeScoutJobs: false));
    public static readonly UnitDefinition SiegeTankSieged = new("SiegeTankSieged", MobileCore(canTakeScoutJobs: false));
    public static readonly UnitDefinition Cyclone = new("Cyclone", MobileCore());
    public static readonly UnitDefinition Thor = new("Thor", MobileCore());
    public static readonly UnitDefinition VikingFighter = new("VikingFighter", MobileCore());
    public static readonly UnitDefinition VikingAssault = new("VikingAssault", MobileCore());
    public static readonly UnitDefinition Medivac = new("Medivac", SupportAirCore());
    public static readonly UnitDefinition Liberator = new("Liberator", MobileCore());
    public static readonly UnitDefinition LiberatorAG = new("LiberatorAG", MobileCore());
    // Support aircraft reposition and escort; they do not inherit weapon-driven
    // attack/stutter-step or front-line combat state machines.
    private static UnitCapabilityDefinition[] SupportAirCore() =>
    [
        Capability(UnitBehaviorCatalog.MoveTowardsFsm, UnitBehaviorCatalog.LowDpsProcessingGroup),
        Capability(UnitBehaviorCatalog.MoveAwayFsm, UnitBehaviorCatalog.LowDpsProcessingGroup),
        Capability(UnitBehaviorCatalog.FollowFsm, UnitBehaviorCatalog.LowDpsProcessingGroup),
        Capability(UnitBehaviorCatalog.PatrolFsm, UnitBehaviorCatalog.LowDpsProcessingGroup),
        Capability(UnitBehaviorCatalog.GoalActionFsm, UnitBehaviorCatalog.GoalActionProcessingGroup)
    ];

    public static readonly UnitDefinition Raven = new("Raven", SupportAirCore());
    public static readonly UnitDefinition Banshee = new("Banshee", MobileCore());
    public static readonly UnitDefinition Battlecruiser = new("Battlecruiser", MobileCore());

    public static IReadOnlyList<UnitDefinition> InitialSet => [SCV, Probe, Drone, Zealot, Marine, Marauder, Zergling, Reaper, Ghost, Hellion, Hellbat, WidowMine, SiegeTank, SiegeTankSieged, Cyclone, Thor, VikingFighter, VikingAssault, Medivac, Liberator, LiberatorAG, Raven, Banshee, Battlecruiser];

    private static readonly IReadOnlyDictionary<string, UnitDefinition> ByKind =
        InitialSet.ToDictionary(definition => definition.UnitKind, StringComparer.OrdinalIgnoreCase);

    public static bool TryGet(string unitKind, out UnitDefinition definition)
    {
        if (string.IsNullOrWhiteSpace(unitKind))
        {
            definition = null!;
            return false;
        }

        return ByKind.TryGetValue(unitKind, out definition!);
    }
}
