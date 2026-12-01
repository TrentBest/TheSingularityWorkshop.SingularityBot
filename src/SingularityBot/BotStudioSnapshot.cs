namespace SingularityBot;

/// <summary>
/// Immutable read-only telemetry published by the bot runtime for local
/// authoring and inspection clients. It contains observations, never commands.
/// </summary>
public sealed record BotStudioSnapshot(
    long Sequence,
    DateTimeOffset CapturedAtUtc,
    string Lifecycle,
    string MapName,
    uint GameLoop,
    string ActualRace,
    string ActiveModeId,
    string GamePhase,
    uint Minerals,
    uint Vespene,
    uint FoodUsed,
    uint FoodCap,
    int VisibleFriendlyUnits,
    int VisibleEnemyUnits,
    int VisibleWorkers,
    int BuildJobCount,
    int StrategicJobCount)
{
    /// <summary>Current adaptive worker-scout lifecycle state.</summary>
    public string WorkerScoutStatus { get; init; } = "Idle";

    /// <summary>SC2 tag of the worker currently assigned to spawn scouting, when active.</summary>
    public ulong? WorkerScoutWorkerTag { get; init; }

    /// <summary>One-based opponent spawn candidate currently being investigated.</summary>
    public int WorkerScoutTargetIndex { get; init; }

    /// <summary>Total opponent spawn candidates in the current investigation.</summary>
    public int WorkerScoutTargetCount { get; init; }

    /// <summary>Current target coordinates, when a scout is active.</summary>
    public float? WorkerScoutTargetX { get; init; }
    public float? WorkerScoutTargetY { get; init; }
}
