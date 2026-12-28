using SC2APIProtocol;
using SingularityBot.Observation;
using TheSingularityWorkshop.FSM_API;

namespace SingularityBot.Behavior;

/// <summary>
/// Uses SC2's per-unit available-ability query to prove whether an SCV can spray.
/// If available, issues spray, waits for the correlated result, then explicitly
/// resumes the same mineral route using Smart. No ability ID is guessed.
/// </summary>
public sealed class Sc2OpeningSprayController : IDisposable
{
    private const string FsmName = "SingularityBot.OpeningSprayControlProof";
    private const string NotStarted = "NotStarted";
    private const string AwaitingAbilityQuery = "AwaitingAbilityQuery";
    private const string SprayReady = "SprayReady";
    private const string SpraySubmitted = "SpraySubmitted";
    private const string SmartReady = "SmartReady";
    private const string SmartSubmitted = "SmartSubmitted";
    private const string Complete = "Complete";
    private const string Unavailable = "Unavailable";
    private static readonly object DefinitionSync = new();
    private static bool _definitionRegistered;

    private SprayContext _context = null!;
    private BotFsmHandle _handle = null!;
    private bool _disposed;

    public ulong? WorkerTag => _context.WorkerTag;
    public bool IsSmartSubmissionRequested => _context.SmartSubmissionRequested;
    public bool IsComplete =>
        !_disposed &&
        (_handle.CurrentState == Complete || _handle.CurrentState == Unavailable);

    public Sc2OpeningSprayController()
    {
        RegisterDefinition();
        Reset();
    }

    /// <summary>Starts a clean opening-control proof lifecycle for a new match.</summary>
    public void Reset()
    {
        if (_handle is not null)
        {
            _context.IsValid = false;
            BotFsmApi.Interaction.DestroyInstance(_handle);
        }

        _context = new SprayContext();
        _handle = BotFsmApi.Create.CreateInstance(
            FsmName, _context, UnitBehaviorCatalog.ProductionProcessingGroup);
        _disposed = false;
    }

    public RequestQuery PrepareAbilityQuery(
        NormalizedObservation observation,
        IReadOnlyDictionary<ulong, WorkerResourceAssignment> assignments,
        Sc2GameDataCatalog gameData,
        bool initialScvProductionObserved,
        WorkerResourceAssignmentPlanner planner)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(assignments);
        ArgumentNullException.ThrowIfNull(gameData);
        ArgumentNullException.ThrowIfNull(planner);

        if (_handle.CurrentState != NotStarted || !initialScvProductionObserved ||
            _context.QuerySubmissionRequested || _context.UnavailableRequested)
            return null;

        if (gameData.SprayAbilityId is not > 0 || gameData.SmartAbilityId is not > 0)
        {
            _context.UnavailableRequested = true;
            Console.WriteLine("[Control proof] SC2 game data did not expose both an unambiguous Spray ability and a Smart ability; no Spray command will be fabricated.");
            return null;
        }

        foreach (var assignment in assignments.Values.OrderBy(item => item.WorkerTag))
        {
            var worker = observation.Units.FirstOrDefault(unit =>
                unit.Tag == assignment.WorkerTag &&
                unit.Alliance == UnitAlliance.Self &&
                unit.IsLiveVisible &&
                unit.UnitKind.Equals("SCV", StringComparison.OrdinalIgnoreCase) &&
                !unit.HasCargo &&
                !observation.DeadUnitTags.Contains(unit.Tag));

            if (worker is null)
                continue;

            _context.WorkerTag = worker.Tag;
            _context.Assignment = assignment;
            _context.SprayAbilityId = gameData.SprayAbilityId;
            _context.SmartAbilityId = gameData.SmartAbilityId;
            planner.Reserve(worker.Tag);

            var query = new RequestQuery();
            query.Abilities.Add(new RequestQueryAvailableAbilities { UnitTag = worker.Tag });
            _context.QuerySubmissionRequested = true;
            return query;
        }

        return null;
    }

    public void OnQueryResult(ResponseQuery response, WorkerResourceAssignmentPlanner planner)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(planner);
        if (!_context.QuerySubmissionRequested || _context.AbilityQueryResolved)
            return;

        var workerAbilities = response?.Abilities.FirstOrDefault(item => item.UnitTag == _context.WorkerTag);
        var spray = workerAbilities?.Abilities.FirstOrDefault(item =>
            item.AbilityId == checked((int)_context.SprayAbilityId!.Value));

        _context.AbilityQueryResolved = true;
        _context.SprayAvailable = spray is not null;
        _context.RequiresPoint = spray?.RequiresPoint == true;

        if (spray is null)
        {
            Restore(planner);
            Console.WriteLine($"[Control proof] SCV {_context.WorkerTag} does not report Spray as an available ability; restored its mineral assignment.");
            return;
        }

        Console.WriteLine($"[Control proof] SC2 confirms Spray ability {_context.SprayAbilityId} is available to SCV {_context.WorkerTag}.");
    }

    public SC2APIProtocol.Action TryCreateAction(
        NormalizedObservation observation,
        Sc2GameDataCatalog gameData,
        WorkerResourceAssignmentPlanner planner)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(gameData);
        ArgumentNullException.ThrowIfNull(planner);

        if (_context.WorkerTag is not ulong workerTag ||
            (_handle.CurrentState != SprayReady && _handle.CurrentState != SmartReady))
            return null;

        if (observation.DeadUnitTags.Contains(workerTag))
        {
            planner.Unreserve(workerTag);
            _context.WorkerInvalidated = true;
            return null;
        }

        var worker = observation.Units.FirstOrDefault(unit =>
            unit.Tag == workerTag &&
            unit.Alliance == UnitAlliance.Self &&
            unit.IsLiveVisible &&
            unit.UnitKind.Equals("SCV", StringComparison.OrdinalIgnoreCase));

        if (worker is null || worker.HasCargo)
            return null;

        if (_handle.CurrentState == SprayReady)
        {
            if (_context.SpraySubmissionRequested)
                return null;

            var command = new ActionRawUnitCommand
            {
                AbilityId = checked((int)_context.SprayAbilityId!.Value),
                UnitTags = { workerTag },
                QueueCommand = false
            };
            if (_context.RequiresPoint)
                command.TargetWorldSpacePos = new Point2D { X = worker.PositionX, Y = worker.PositionY };

            var action = new SC2APIProtocol.Action { ActionRaw = new ActionRaw { UnitCommand = command } };
            _context.SpraySubmissionRequested = true;
            return action;
        }

        if (_context.SmartSubmissionRequested)
            return null;

        if (_context.SmartAbilityId is not > 0)
        {
            Restore(planner);
            _context.MineralUnavailable = true;
            return null;
        }

        var mineralVisible = _context.Assignment is not null && observation.Units.Any(unit =>
            unit.Tag == _context.Assignment.MineralTag &&
            unit.Alliance == UnitAlliance.Neutral &&
            unit.IsLiveVisible &&
            unit.UnitKind.Contains("MineralField", StringComparison.OrdinalIgnoreCase));

        if (!mineralVisible)
        {
            Restore(planner);
            _context.MineralUnavailable = true;
            Console.WriteLine($"[Control proof] SCV {workerTag} cannot resume its original mineral route because mineral {_context.Assignment?.MineralTag} is not visible.");
            return null;
        }

        var smartAction = new SC2APIProtocol.Action
        {
            ActionRaw = new ActionRaw
            {
                UnitCommand = new ActionRawUnitCommand
                {
                    AbilityId = checked((int)_context.SmartAbilityId.Value),
                    UnitTags = { workerTag },
                    TargetUnitTag = _context.Assignment!.MineralTag,
                    QueueCommand = false
                }
            }
        };
        _context.SmartSubmissionRequested = true;
        return smartAction;
    }

    /// <summary>Resolves only the correlated Spray action result into context evidence.</summary>
    public void OnSprayActionResult(ActionResult? result, WorkerResourceAssignmentPlanner planner)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(planner);
        if (!_context.SpraySubmissionRequested || _context.SprayResultReceived)
            return;

        _context.SprayResultReceived = true;
        _context.SprayResultSucceeded = result == ActionResult.Success;
        if (!_context.SprayResultSucceeded)
            Restore(planner);
    }

    /// <summary>Resolves only the correlated Smart return-to-mining action result.</summary>
    public void OnSmartActionResult(ActionResult? result, WorkerResourceAssignmentPlanner planner)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(planner);
        if (!_context.SmartSubmissionRequested || _context.SmartResultReceived)
            return;

        _context.SmartResultReceived = true;
        _context.SmartResultSucceeded = result == ActionResult.Success;
        Restore(planner);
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
                .State(NotStarted)
                .State(AwaitingAbilityQuery)
                .State(SprayReady)
                .State(
                    SpraySubmitted,
                    onExit: context => ((SprayContext)context).SpraySubmissionRequested = false)
                .State(SmartReady)
                .State(
                    SmartSubmitted,
                    onExit: context => ((SprayContext)context).SmartSubmissionRequested = false)
                .State(Complete)
                .State(Unavailable)
                .WithInitialState(NotStarted)
                .Transition(NotStarted, AwaitingAbilityQuery,
                    context => ((SprayContext)context).QuerySubmissionRequested)
                .Transition(NotStarted, Unavailable,
                    context => ((SprayContext)context).UnavailableRequested)
                .Transition(AwaitingAbilityQuery, SprayReady,
                    context =>
                    {
                        var spray = (SprayContext)context;
                        return spray.AbilityQueryResolved && spray.SprayAvailable;
                    })
                .Transition(AwaitingAbilityQuery, Unavailable,
                    context =>
                    {
                        var spray = (SprayContext)context;
                        return spray.AbilityQueryResolved && !spray.SprayAvailable;
                    })
                .Transition(SprayReady, SpraySubmitted,
                    context => ((SprayContext)context).SpraySubmissionRequested)
                .Transition(SprayReady, Unavailable,
                    context => ((SprayContext)context).WorkerInvalidated)
                .Transition(SpraySubmitted, SmartReady,
                    context =>
                    {
                        var spray = (SprayContext)context;
                        return spray.SprayResultReceived && spray.SprayResultSucceeded;
                    })
                .Transition(SpraySubmitted, Unavailable,
                    context =>
                    {
                        var spray = (SprayContext)context;
                        return spray.SprayResultReceived && !spray.SprayResultSucceeded;
                    })
                .Transition(SmartReady, SmartSubmitted,
                    context => ((SprayContext)context).SmartSubmissionRequested)
                .Transition(SmartReady, Unavailable,
                    context =>
                    {
                        var spray = (SprayContext)context;
                        return spray.WorkerInvalidated || spray.MineralUnavailable;
                    })
                .Transition(SmartSubmitted, Complete,
                    context =>
                    {
                        var spray = (SprayContext)context;
                        return spray.SmartResultReceived && spray.SmartResultSucceeded;
                    })
                .Transition(SmartSubmitted, Unavailable,
                    context =>
                    {
                        var spray = (SprayContext)context;
                        return spray.SmartResultReceived && !spray.SmartResultSucceeded;
                    })
                .BuildDefinition();

            _definitionRegistered = true;
        }
    }

    private void Restore(WorkerResourceAssignmentPlanner planner)
    {
        if (_context.WorkerTag is not ulong workerTag)
            return;

        if (_context.Assignment is not null)
            planner.Restore(_context.Assignment);
        else
            planner.Unreserve(workerTag);
    }

    private sealed class SprayContext : IStateContext
    {
        public string Name { get; set; } = "OpeningSprayControlProof";
        public bool IsValid { get; set; } = true;
        public ulong? WorkerTag { get; set; }
        public WorkerResourceAssignment? Assignment { get; set; }
        public uint? SprayAbilityId { get; set; }
        public uint? SmartAbilityId { get; set; }
        public bool RequiresPoint { get; set; }
        public bool QuerySubmissionRequested { get; set; }
        public bool AbilityQueryResolved { get; set; }
        public bool SprayAvailable { get; set; }
        public bool UnavailableRequested { get; set; }
        public bool SpraySubmissionRequested { get; set; }
        public bool SprayResultReceived { get; set; }
        public bool SprayResultSucceeded { get; set; }
        public bool SmartSubmissionRequested { get; set; }
        public bool SmartResultReceived { get; set; }
        public bool SmartResultSucceeded { get; set; }
        public bool WorkerInvalidated { get; set; }
        public bool MineralUnavailable { get; set; }
    }
}
