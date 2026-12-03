using System.Globalization;
using SingularityBot.Observation;
using SingularityBot.Spatial;

namespace SingularityBot.Behavior;

/// <summary>
/// Writes a per-frame trace of the opening build-order gates beside the other
/// local diagnostics. This is intentionally observational: it never changes
/// command selection or timing.
/// </summary>
public sealed class Sc2OpeningTraceRecorder : IDisposable
{
    private StreamWriter _writer;
    private StreamWriter _latestWriter;
    private string _path;
    private string _latestPath;

    public void Start(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            _path = Path.Combine(directory, $"opening-trace-{DateTime.UtcNow:yyyyMMddTHHmmssfffZ}.csv");
            _latestPath = Path.Combine(directory, "opening-trace-latest.csv");
            _writer = new StreamWriter(_path, false);
            _latestWriter = new StreamWriter(_latestPath, false);
            _writer.WriteLine("gameLoop,minerals,vespene,foodUsed,foodCap,scvCount,marineCount,commandCenterCount,orbitalCount,refineryCount,engineeringBayCount,barracksCount,depotCount,enemyVisibleCount,enemyMarineCount,enemyRangedCount,activeBuildJobs,builderTag,builderX,builderY,candidateCount,placementQueryPending,placementX,placementY,moveSubmitted,dispatched,buildSubmitted,completed,builderActionAbility,builderActionX,builderActionY,marineActionSubmitted,spatialMapAvailable,expansionX,expansionY,expansionStarted,expansionComplete,firstBarracksBuilderTag,firstBarracksReleasedBuilderTag,firstBarracksComplete,firstMarineObserved,targetBarracksCount,secondBarracksBuilderTag,secondBarracksX,secondBarracksY,requiresSupplyDepot,requiresCommandCenter,supplyDepotBuilderTag,supplyDepotX,supplyDepotY,supplyDepotMoveSubmitted,supplyDepotBuildSubmitted,supplyDepotComplete,thirdSupplyDepotBuilderTag,thirdSupplyDepotX,thirdSupplyDepotY,thirdSupplyDepotMoveSubmitted,thirdSupplyDepotBuildSubmitted,thirdSupplyDepotComplete,dispatchSchedule,elapsedMatchSecondsAtBuilderSelection,builderSelectedGameLoop,moveRequestGameLoop,buildRequestGameLoop,observedCompletionGameLoop,affordableGameLoop,travelGameLoops,affordabilityWaitGameLoops,constructionGameLoops,builderCandidateSummary,mineralIncomePerGameLoop,predictedAffordableGameLoop,predictedMineralsAtArrival,estimatedTravelGameLoops");
            _latestWriter.WriteLine("gameLoop,minerals,vespene,foodUsed,foodCap,scvCount,marineCount,commandCenterCount,orbitalCount,refineryCount,engineeringBayCount,barracksCount,depotCount,enemyVisibleCount,enemyMarineCount,enemyRangedCount,activeBuildJobs,builderTag,builderX,builderY,candidateCount,placementQueryPending,placementX,placementY,moveSubmitted,dispatched,buildSubmitted,completed,builderActionAbility,builderActionX,builderActionY,marineActionSubmitted,spatialMapAvailable,expansionX,expansionY,expansionStarted,expansionComplete,firstBarracksBuilderTag,firstBarracksReleasedBuilderTag,firstBarracksComplete,firstMarineObserved,targetBarracksCount,secondBarracksBuilderTag,secondBarracksX,secondBarracksY,requiresSupplyDepot,requiresCommandCenter,supplyDepotBuilderTag,supplyDepotX,supplyDepotY,supplyDepotMoveSubmitted,supplyDepotBuildSubmitted,supplyDepotComplete,thirdSupplyDepotBuilderTag,thirdSupplyDepotX,thirdSupplyDepotY,thirdSupplyDepotMoveSubmitted,thirdSupplyDepotBuildSubmitted,thirdSupplyDepotComplete,dispatchSchedule,elapsedMatchSecondsAtBuilderSelection,builderSelectedGameLoop,moveRequestGameLoop,buildRequestGameLoop,observedCompletionGameLoop,affordableGameLoop,travelGameLoops,affordabilityWaitGameLoops,constructionGameLoops,builderCandidateSummary,mineralIncomePerGameLoop,predictedAffordableGameLoop,predictedMineralsAtArrival,estimatedTravelGameLoops");
            _writer.Flush();
            _latestWriter.Flush();
            Console.WriteLine($"[Diagnostics] Opening trace: {_path}");
            Console.WriteLine($"[Diagnostics] Latest opening trace (repository sync target): {_latestPath}");
        }
        catch (Exception exception)
        {
            Console.WriteLine($"[Diagnostics] Opening trace unavailable: {exception.Message}");
            _writer?.Dispose();
            _writer = null;
            _latestWriter?.Dispose();
            _latestWriter = null;
        }
    }

    public void RecordFrame(
        NormalizedObservation observation,
        Sc2OpeningBuilderController builder,
        SC2APIProtocol.Action builderAction,
        bool marineActionSubmitted,
        bool spatialMapAvailable,
        int activeBuildJobs = 0,
        Sc2ExpansionCommandCenterController expansion = null,
        Sc2OpeningMarineController openingMarine = null,
        Sc2SecondBarracksController secondBarracks = null,
        Sc2OpeningBuilderController supplyDepot = null,
        Sc2OpeningBuilderController thirdSupplyDepot = null)
    {
        if (_writer is null)
            return;

        var units = observation.Units;
        var scvs = units.Where(unit => Is(unit, "SCV")).ToArray();
        var commandCenters = units.Where(unit => Is(unit, "CommandCenter") || Is(unit, "OrbitalCommand")).ToArray();
        var enemies = units.Where(unit => unit.Alliance == UnitAlliance.Enemy && unit.IsLiveVisible).ToArray();
        var builderUnit = builder.BuilderTag is ulong tag
            ? units.FirstOrDefault(unit => unit.Tag == tag)
            : null;
        var placement = builder.Placement;
        var command = builderAction?.ActionRaw?.UnitCommand;
        var target = command?.TargetWorldSpacePos;
        var row = new[]
        {
            N(observation.GameLoop), N(observation.Minerals), N(observation.Vespene), N(observation.FoodUsed), N(observation.FoodCap),
            N(scvs.Length), N(units.Count(unit => Is(unit, "Marine"))), N(commandCenters.Length),
            N(units.Count(unit => Is(unit, "OrbitalCommand"))), N(units.Count(unit => Is(unit, "Refinery"))),
            N(units.Count(unit => Is(unit, "EngineeringBay"))), N(units.Count(unit => Is(unit, "Barracks"))),
            N(units.Count(unit => Is(unit, "SupplyDepot") || Is(unit, "SupplyDepotLowered"))),
            N(enemies.Length), N(enemies.Count(unit => unit.UnitKind.Equals("Marine", StringComparison.OrdinalIgnoreCase))),
            N(enemies.Count(unit => unit.UnitKind.Contains("Marauder", StringComparison.OrdinalIgnoreCase) ||
                unit.UnitKind.Contains("Stalker", StringComparison.OrdinalIgnoreCase) ||
                unit.UnitKind.Contains("Roach", StringComparison.OrdinalIgnoreCase) ||
                unit.UnitKind.Contains("Hydralisk", StringComparison.OrdinalIgnoreCase))),
            N(activeBuildJobs),
            builder.BuilderTag?.ToString(CultureInfo.InvariantCulture) ?? "",
            builderUnit?.PositionX.ToString("F3", CultureInfo.InvariantCulture) ?? "",
            builderUnit?.PositionY.ToString("F3", CultureInfo.InvariantCulture) ?? "",
            N(builder.CandidateCount), B(builder.IsPlacementQueryPending),
            placement?.X.ToString("F3", CultureInfo.InvariantCulture) ?? "",
            placement?.Y.ToString("F3", CultureInfo.InvariantCulture) ?? "",
            B(builder.IsMoveSubmitted), B(builder.IsDispatched), B(builder.IsBuildSubmitted), B(builder.IsCompleted),
            command?.AbilityId.ToString(CultureInfo.InvariantCulture) ?? "",
            target?.X.ToString("F3", CultureInfo.InvariantCulture) ?? "",
            target?.Y.ToString("F3", CultureInfo.InvariantCulture) ?? "",
            B(marineActionSubmitted), B(spatialMapAvailable),
            expansion?.ExpansionLocation?.X.ToString("F3", CultureInfo.InvariantCulture) ?? "",
            expansion?.ExpansionLocation?.Y.ToString("F3", CultureInfo.InvariantCulture) ?? "",
            B(expansion?.IsStarted ?? false), B(expansion?.IsComplete ?? false),
            openingMarine?.BuilderTag?.ToString(CultureInfo.InvariantCulture) ?? "",
            openingMarine?.ReleasedBuilderTag?.ToString(CultureInfo.InvariantCulture) ?? "",
            B(openingMarine?.BarracksComplete ?? false), B(openingMarine?.MarineObserved ?? false),
            N(secondBarracks?.TargetBarracksCount ?? 0),
            secondBarracks?.BuilderTag?.ToString(CultureInfo.InvariantCulture) ?? "",
            secondBarracks?.Site?.X.ToString("F3", CultureInfo.InvariantCulture) ?? "",
            secondBarracks?.Site?.Y.ToString("F3", CultureInfo.InvariantCulture) ?? "",
            B(secondBarracks?.RequiresSupplyDepot ?? false),
            B(secondBarracks?.RequiresCommandCenter ?? false),
            supplyDepot?.BuilderTag?.ToString(CultureInfo.InvariantCulture) ?? "",
            supplyDepot?.Placement?.X.ToString("F3", CultureInfo.InvariantCulture) ?? "",
            supplyDepot?.Placement?.Y.ToString("F3", CultureInfo.InvariantCulture) ?? "",
            B(supplyDepot?.IsMoveSubmitted ?? false),
            B(supplyDepot?.IsBuildSubmitted ?? false),
            B(supplyDepot?.IsCompleted ?? false),
            thirdSupplyDepot?.BuilderTag?.ToString(CultureInfo.InvariantCulture) ?? "",
            thirdSupplyDepot?.Placement?.X.ToString("F3", CultureInfo.InvariantCulture) ?? "",
            thirdSupplyDepot?.Placement?.Y.ToString("F3", CultureInfo.InvariantCulture) ?? "",
            B(thirdSupplyDepot?.IsMoveSubmitted ?? false),
            B(thirdSupplyDepot?.IsBuildSubmitted ?? false),
            B(thirdSupplyDepot?.IsCompleted ?? false),
            "arrival-convergence-v1",
            builder.BuilderTag is null ? "" : builder.BuilderSelectedElapsedMatchSeconds?.ToString("F3", CultureInfo.InvariantCulture) ?? "",
            N(builder.BuilderSelectedGameLoop),
            N(builder.MoveRequestGameLoop),
            N(builder.BuildRequestGameLoop),
            builder.CompletionGameLoop?.ToString(CultureInfo.InvariantCulture) ?? "",
            builder.AffordableGameLoop?.ToString(CultureInfo.InvariantCulture) ?? "",
            builder.MoveRequestGameLoop > 0 && builder.BuildRequestGameLoop >= builder.MoveRequestGameLoop
                ? N(builder.BuildRequestGameLoop - builder.MoveRequestGameLoop) : "",
            builder.AffordableGameLoop is uint affordableLoop && builder.BuildRequestGameLoop >= affordableLoop
                ? N(builder.BuildRequestGameLoop - affordableLoop) : "",
            builder.CompletionGameLoop is uint completedLoop && completedLoop >= builder.BuildRequestGameLoop && builder.BuildRequestGameLoop > 0
                ? N(completedLoop - builder.BuildRequestGameLoop) : "",
            Csv(builder.BuilderCandidateSummary),
            builder.MineralIncomePerGameLoop.ToString("F4", CultureInfo.InvariantCulture),
            builder.PredictedAffordableGameLoop?.ToString(CultureInfo.InvariantCulture) ?? "",
            N(builder.PredictedMineralsAtArrival),
            N(builder.EstimatedTravelGameLoops)
        };
        var csvRow = string.Join(",", row);
        _writer.WriteLine(csvRow);
        _latestWriter?.WriteLine(csvRow);
        _writer.Flush();
        _latestWriter?.Flush();
    }

    /// <summary>
    /// Records the production planner's decision alongside the opening trace.
    /// This is diagnostic-only and does not participate in action selection.
    /// </summary>
    public void RecordProductionDecision(
        uint gameLoop,
        uint minerals,
        uint reservedScvMinerals,
        uint orbitalMineralReservation,
        ulong? reservedCommandCenterTag,
        bool barracksCommitted,
        uint? barracksCompletionGameLoop,
        uint scvBuildTimeGameLoops,
        uint handoffBufferGameLoops,
        OpeningProductionScheduleDecision? schedule,
        bool actionSubmitted,
        ulong? actionCommandCenterTag,
        bool trainingOrderObserved,
        string fsmState,
        string scheduleBlockReason,
        string orbitalReservationReason)
    {
        var decision = schedule is OpeningProductionScheduleDecision value
            ? $"eligible={value.IsEligible};reason={value.Reason};latestSafeStart={value.LatestSafeStartGameLoop?.ToString(CultureInfo.InvariantCulture) ?? "none"}"
            : "eligible=unknown;reason=not-evaluated;latestSafeStart=none";
        var details =
            $"minerals={minerals};reservedScvMinerals={reservedScvMinerals};orbitalMineralReservation={orbitalMineralReservation};" +
            $"reservedCommandCenter={reservedCommandCenterTag?.ToString(CultureInfo.InvariantCulture) ?? "none"};" +
            $"barracksCommitted={B(barracksCommitted)};barracksCompletionLoop={barracksCompletionGameLoop?.ToString(CultureInfo.InvariantCulture) ?? "none"};" +
            $"scvBuildLoops={scvBuildTimeGameLoops};handoffBufferLoops={handoffBufferGameLoops};{decision};" +
            $"actionSubmitted={B(actionSubmitted)};actionCommandCenter={actionCommandCenterTag?.ToString(CultureInfo.InvariantCulture) ?? "none"};" +
            $"trainingOrderObserved={B(trainingOrderObserved)};fsmState={fsmState ?? "unknown"};" +
            $"scheduleBlockReason={scheduleBlockReason ?? ""};orbitalReservationReason={orbitalReservationReason ?? ""}";
        RecordEvent("scv-production-decision", gameLoop, details);
    }

    public void RecordEvent(string eventName, uint gameLoop, string details)
    {
        if (_writer is null)
            return;
        // Events are written as comment rows so the CSV remains easy to inspect.
        var eventRow = $"#event,{gameLoop},{Escape(eventName)},{Escape(details)}";
        _writer.WriteLine(eventRow);
        _latestWriter?.WriteLine(eventRow);
        _writer.Flush();
        _latestWriter?.Flush();
    }

    public void Dispose()
    {
        _writer?.Flush();
        _writer?.Dispose();
        _writer = null;
        _latestWriter?.Flush();
        _latestWriter?.Dispose();
        _latestWriter = null;
        if (_path is not null)
            Console.WriteLine($"[Diagnostics] Opening trace saved: {_path}");
        if (_latestPath is not null)
            Console.WriteLine($"[Diagnostics] Latest opening trace saved: {_latestPath}");
    }

    private static bool Is(UnitObservationFacts unit, string kind) =>
        unit.Alliance == UnitAlliance.Self &&
        unit.IsLiveVisible &&
        unit.UnitKind.Equals(kind, StringComparison.OrdinalIgnoreCase);

    private static string N(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string N(uint value) => value.ToString(CultureInfo.InvariantCulture);
    private static string B(bool value) => value ? "1" : "0";
    private static string Csv(string value) => "\"" + (value ?? string.Empty).Replace("\"", "\"\"") + "\"";
    private static string Escape(string value) => "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";
}
