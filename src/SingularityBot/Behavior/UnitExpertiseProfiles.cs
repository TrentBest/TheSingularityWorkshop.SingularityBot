namespace SingularityBot.Behavior;

/// <summary>
/// Initial tuning hypotheses for the first expertise set. These values are
/// provisional and must be calibrated against replay evidence. Capability
/// composition lives independently in UnitDefinitions.
/// </summary>
public sealed record UnitExpertiseProfile(
    string UnitKind,
    bool IsWorker,
    int PreferredEngagementRange,
    double RetreatHealthFraction,
    int PreferredGroupSize);

public static class UnitExpertiseProfiles
{
    public static readonly UnitExpertiseProfile SCV =
        new("SCV", true, 0, 0.20, 1);

    public static readonly UnitExpertiseProfile Probe =
        new("Probe", true, 0, 0.20, 1);

    public static readonly UnitExpertiseProfile Drone =
        new("Drone", true, 0, 0.20, 1);

    public static readonly UnitExpertiseProfile Zealot =
        new("Zealot", false, 1, 0.25, 2);

    public static readonly UnitExpertiseProfile Marine =
        new("Marine", false, 5, 0.30, 4);

    public static readonly UnitExpertiseProfile Marauder =
        new("Marauder", false, 6, 0.35, 3);

    public static readonly UnitExpertiseProfile Zergling =
        new("Zergling", false, 1, 0.20, 6);

    public static readonly UnitExpertiseProfile Reaper = new("Reaper", false, 5, 0.30, 2);
    public static readonly UnitExpertiseProfile Ghost = new("Ghost", false, 6, 0.30, 2);
    public static readonly UnitExpertiseProfile Hellion = new("Hellion", false, 5, 0.30, 3);
    public static readonly UnitExpertiseProfile Hellbat = new("Hellbat", false, 2, 0.30, 3);
    public static readonly UnitExpertiseProfile WidowMine = new("WidowMine", false, 5, 0.20, 2);
    public static readonly UnitExpertiseProfile SiegeTank = new("SiegeTank", false, 7, 0.35, 2);
    public static readonly UnitExpertiseProfile SiegeTankSieged = new("SiegeTankSieged", false, 13, 0.35, 2);
    public static readonly UnitExpertiseProfile Cyclone = new("Cyclone", false, 6, 0.35, 2);
    public static readonly UnitExpertiseProfile Thor = new("Thor", false, 7, 0.40, 2);
    public static readonly UnitExpertiseProfile VikingFighter = new("VikingFighter", false, 9, 0.35, 2);
    public static readonly UnitExpertiseProfile VikingAssault = new("VikingAssault", false, 2, 0.35, 2);
    public static readonly UnitExpertiseProfile Medivac = new("Medivac", false, 0, 0.35, 2);
    public static readonly UnitExpertiseProfile Liberator = new("Liberator", false, 10, 0.35, 2);
    public static readonly UnitExpertiseProfile LiberatorAG = new("LiberatorAG", false, 10, 0.35, 2);
    public static readonly UnitExpertiseProfile Raven = new("Raven", false, 10, 0.35, 2);
    public static readonly UnitExpertiseProfile Banshee = new("Banshee", false, 6, 0.35, 2);
    public static readonly UnitExpertiseProfile Battlecruiser = new("Battlecruiser", false, 6, 0.40, 2);

    public static IReadOnlyList<UnitExpertiseProfile> InitialSet =>
        [SCV, Probe, Drone, Zealot, Marine, Marauder, Zergling, Reaper, Ghost, Hellion, Hellbat, WidowMine, SiegeTank, SiegeTankSieged, Cyclone, Thor, VikingFighter, VikingAssault, Medivac, Liberator, LiberatorAG, Raven, Banshee, Battlecruiser];

    private static readonly IReadOnlyDictionary<string, UnitExpertiseProfile> ByKind =
        InitialSet.ToDictionary(profile => profile.UnitKind, StringComparer.OrdinalIgnoreCase);

    public static bool TryGet(string unitKind, out UnitExpertiseProfile profile)
    {
        if (string.IsNullOrWhiteSpace(unitKind))
        {
            profile = null!;
            return false;
        }

        return ByKind.TryGetValue(unitKind, out profile!);
    }
}
