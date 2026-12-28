using SC2APIProtocol;
using SingularityBot.Observation;
using SingularityBot.Spatial;
using TheSingularityWorkshop.FSM_API;

namespace SingularityBot.Behavior;

/// <summary>
/// Leaves the Command Center's native mineral rally untouched while the opening
/// builder is delayed, then explicitly restores it to an observed starting
/// mineral target after the dedicated builder has been dispatched.
/// </summary>
public sealed class Sc2OpeningRallyController : IDisposable
{
    private const string FsmName = "SingularityBot.OpeningRallyRestoration";
    private const string AwaitingDispatch = "AwaitingDispatch";
    private const string RestoreSubmitted = "RestoreSubmitted";
    private const string RestoreAccepted = "RestoreAccepted";
    private static readonly object DefinitionSync = new();
    private static bool _definitionRegistered;

    private RallyContext _context = null!;
    private BotFsmHandle _handle = null!;
    private bool _disposed;
    private bool _configurationFailureReported;

    public Sc2OpeningRallyController()
    {
        RegisterDefinition();
        Reset();
    }

    /// <summary>Projects the accepted terminal state from the authoritative FSM handle.</summary>
    public bool IsRestoreAccepted =>
        !_disposed && _handle.IsValid &&
        string.Equals(_handle.CurrentState, RestoreAccepted, StringComparison.Ordinal);

    /// <summary>
    /// Refreshes this match's lifecycle and retires the previous handle. The host
    /// calls this from OnStart because a bot instance may be reused across matches.
    /// </summary>
    public void Reset()
    {
        if (_handle is not null)
        {
            _context.IsValid = false;
            BotFsmApi.Interaction.DestroyInstance(_handle);
        }

        _context = new RallyContext();
        _handle = BotFsmApi.Create.CreateInstance(
            FsmName, _context, UnitBehaviorCatalog.ProductionProcessingGroup);
        _disposed = false;
        _configurationFailureReported = false;
    }

    public SC2APIProtocol.Action TryCreateAction(
        NormalizedObservation observation,
        SpatialMap spatialMap,
        Sc2GameDataCatalog gameData,
        IReadOnlyDictionary<ulong, WorkerResourceAssignment> assignments,
        bool builderDispatched)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(gameData);
        ArgumentNullException.ThrowIfNull(assignments);

        if (gameData.RallyWorkersAbilityId is not > 0)
        {
            if (!_configurationFailureReported)
            {
                Console.WriteLine("[Opening] Cannot restore the Command Center worker rally: SC2 game data did not expose an unambiguous Rally_Workers ability.");
                _configurationFailureReported = true;
            }
            return null;
        }

        // The FSM owns the persistent phase. SubmissionRequested is only the
        // current command fact that closes the same-frame gap before the host's
        // single production-group update advances AwaitingDispatch.
        if (!string.Equals(_handle.CurrentState, AwaitingDispatch, StringComparison.Ordinal) ||
            _context.SubmissionRequested)
            return null;

        // Never redirect newly produced SCVs toward the Depot before the
        // dedicated builder has actually been dispatched. The Command Center's
        // native mineral rally remains untouched during the opening delay.
        if (!builderDispatched)
            return null;

        var originalMineral = assignments.Values
            .OrderBy(assignment => assignment.WorkerTag)
            .FirstOrDefault();
        if (originalMineral is null)
            return null;

        var townHallVisible = observation.Units.Any(unit =>
            unit.Tag == originalMineral.TownHallTag &&
            unit.Alliance == UnitAlliance.Self &&
            unit.IsLiveVisible &&
            (unit.UnitKind.Equals("CommandCenter", StringComparison.OrdinalIgnoreCase) ||
             unit.UnitKind.Equals("OrbitalCommand", StringComparison.OrdinalIgnoreCase)));
        var mineralStillVisible = observation.Units.Any(unit =>
            unit.Tag == originalMineral.MineralTag &&
            unit.Alliance == UnitAlliance.Neutral &&
            unit.IsLiveVisible &&
            unit.UnitKind.Contains("MineralField", StringComparison.OrdinalIgnoreCase));
        if (!townHallVisible || !mineralStillVisible)
            return null;

        var action = CreateUnitTargetCommand(
            originalMineral.TownHallTag,
            checked((int)gameData.RallyWorkersAbilityId.Value),
            originalMineral.MineralTag);
        _context.SubmissionRequested = true;
        Console.WriteLine($"[Opening] Restoring Command Center {originalMineral.TownHallTag} worker rally to observed mineral {originalMineral.MineralTag} after builder dispatch.");
        return action;
    }

    /// <summary>
    /// Resolves only the action result correlated by the host's submitted-action
    /// route. A missing or rejected result returns the FSM to its retryable phase.
    /// </summary>
    public void OnActionResult(ActionResult? result)
    {
        if (_disposed || _context.ActionResultReceived ||
            (!_context.SubmissionRequested &&
             !string.Equals(_handle.CurrentState, RestoreSubmitted, StringComparison.Ordinal)))
            return;

        _context.ActionResultReceived = true;
        _context.ActionResultSucceeded = result == ActionResult.Success;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _context.IsValid = false;
        BotFsmApi.Interaction.DestroyInstance(_handle);
        _disposed = true;
    }

    private static void RegisterDefinition()
    {
        lock (DefinitionSync)
        {
            if (_definitionRegistered)
                return;

            BotFsmApi.Create.CreateProcessingGroup(UnitBehaviorCatalog.ProductionProcessingGroup);
            BotFsmApi.Create.CreateFiniteStateMachine(
                    FsmName,
                    processRate: -1,
                    processingGroup: UnitBehaviorCatalog.ProductionProcessingGroup)
                .State(AwaitingDispatch)
                .State(
                    RestoreSubmitted,
                    onExit: context =>
                    {
                        var rally = (RallyContext)context;
                        if (rally.ActionResultReceived && !rally.ActionResultSucceeded)
                        {
                            rally.SubmissionRequested = false;
                            rally.ActionResultReceived = false;
                            rally.ActionResultSucceeded = false;
                        }
                    })
                .State(RestoreAccepted)
                .WithInitialState(AwaitingDispatch)
                .Transition(
                    AwaitingDispatch,
                    RestoreSubmitted,
                    context => ((RallyContext)context).SubmissionRequested)
                .Transition(
                    RestoreSubmitted,
                    RestoreAccepted,
                    context =>
                    {
                        var rally = (RallyContext)context;
                        return rally.ActionResultReceived && rally.ActionResultSucceeded;
                    })
                .Transition(
                    RestoreSubmitted,
                    AwaitingDispatch,
                    context =>
                    {
                        var rally = (RallyContext)context;
                        return rally.ActionResultReceived && !rally.ActionResultSucceeded;
                    })
                .BuildDefinition();

            _definitionRegistered = true;
        }
    }

    private static SC2APIProtocol.Action CreateUnitTargetCommand(ulong unitTag, int abilityId, ulong targetTag) =>
        new()
        {
            ActionRaw = new ActionRaw
            {
                UnitCommand = new ActionRawUnitCommand
                {
                    AbilityId = abilityId,
                    UnitTags = { unitTag },
                    TargetUnitTag = targetTag,
                    QueueCommand = false
                }
            }
        };

    private sealed class RallyContext : IStateContext
    {
        public string Name { get; set; } = "OpeningRallyRestoration";
        public bool IsValid { get; set; } = true;
        public bool SubmissionRequested { get; set; }
        public bool ActionResultReceived { get; set; }
        public bool ActionResultSucceeded { get; set; }
    }
}
