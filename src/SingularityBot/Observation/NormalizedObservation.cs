namespace SingularityBot.Observation;

/// <summary>Protocol-independent visibility classification for a unit observation.</summary>
public enum UnitVisibility
{
    Unknown = 0,
    Visible = 1,
    Snapshot = 2,
    Hidden = 3
}

/// <summary>Protocol-independent alliance classification.</summary>
public enum UnitAlliance
{
    Unknown = 0,
    Self = 1,
    Ally = 2,
    Neutral = 3,
    Enemy = 4
}

/// <summary>A normalized unit fact set. Snapshot/hidden entries are never live command targets.</summary>
public sealed record UnitObservationFacts(
    ulong Tag,
    uint UnitTypeId,
    string UnitKind,
    int OwnerId,
    UnitAlliance Alliance,
    UnitVisibility Visibility,
    float Health,
    float HealthMax,
    float Shield,
    float ShieldMax,
    float BuildProgress,
    float PositionX,
    float PositionY,
    bool HasPosition,
    bool HasCargo,
    bool HasOrders,
    bool IsFlying,
    bool IsBurrowed,
    bool IsHallucination,
    uint GameLoop)
{
    /// <summary>Whether the SC2 observation actually captured the unit's powered flag.</summary>
    public bool HasPowerEvidence { get; init; }

    /// <summary>SC2-reported power state; meaningful only when HasPowerEvidence is true.</summary>
    public bool IsPowered { get; init; }

    /// <summary>Remaining weapon cooldown in game-loop units, as reported by SC2.</summary>
    public float WeaponCooldownRemaining { get; init; }

    /// <summary>Observed SC2 unit collision radius in world units.</summary>
    public float CollisionRadius { get; init; }

    /// <summary>Current unit energy as reported by the SC2 observation.</summary>
    public float Energy { get; init; }

    /// <summary>Remaining Vespene in a geyser or Refinery, as reported by SC2 raw unit data.</summary>
    public uint VespeneContents { get; init; }

    /// <summary>Remaining minerals in a mineral field, as reported by SC2 raw unit data.</summary>
    public uint MineralContents { get; init; }

    /// <summary>Remaining timed-life or buff duration in SC2 game loops, when captured.</summary>
    public int TimedLifeRemainingGameLoops { get; init; }

    /// <summary>Maximum timed-life or buff duration in SC2 game loops, when captured.</summary>
    public int TimedLifeMaximumGameLoops { get; init; }

    /// <summary>Optional fields actually populated by the normalizer; manually authored facts default to full capture.</summary>
    public ObservationFields CapturedFields { get; init; } = ObservationFields.All;

    /// <summary>Raw SC2 buff IDs observed on this unit; used to reconcile timed abilities such as Inject.</summary>
    public IReadOnlySet<uint> BuffIds { get; init; } = new HashSet<uint>();

    public IReadOnlyList<UnitOrderObservationFacts> Orders { get; init; } = Array.Empty<UnitOrderObservationFacts>();

    public bool IsLiveVisible => Visibility == UnitVisibility.Visible;
}

/// <summary>Protocol-independent target data for one observed SC2 order.</summary>
public sealed record UnitOrderObservationFacts(
    uint AbilityId,
    ulong? TargetUnitTag,
    float? TargetPositionX,
    float? TargetPositionY);

/// <summary>Immutable normalized view of one SC2 observation.</summary>
public sealed class NormalizedObservation
{
    public NormalizedObservation(
        uint gameLoop,
        uint playerId,
        IReadOnlyList<UnitObservationFacts> units,
        IReadOnlySet<ulong> deadUnitTags)
    {
        GameLoop = gameLoop;
        PlayerId = playerId;
        Units = units ?? throw new ArgumentNullException(nameof(units));
        DeadUnitTags = deadUnitTags ?? throw new ArgumentNullException(nameof(deadUnitTags));
    }

    public uint GameLoop { get; }
    public uint PlayerId { get; }
    public IReadOnlyList<UnitObservationFacts> Units { get; }
    public IReadOnlySet<ulong> DeadUnitTags { get; }
    public uint Minerals { get; init; }
    public uint Vespene { get; init; }
    public uint FoodUsed { get; init; }
    public uint FoodCap { get; init; }
    /// <summary>SC2's authoritative aggregate count of friendly workers with no orders.</summary>
    public uint IdleWorkerCount { get; init; }
    /// <summary>Distinguishes a captured zero from absent PlayerCommon/field data.</summary>
    public bool HasIdleWorkerCountEvidence { get; init; }
    public ObservationFields CapturedFields { get; init; } = ObservationFields.All;
}
