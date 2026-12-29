using TheSingularityWorkshop.FSM_API;
using FsmApi = SingularityBot.Behavior.BotFsmApi;

namespace SingularityBot.Behavior;

/// <summary>
/// Enforces the match-level decision order: executive reaction, subordinate
/// policy, executive review, then per-unit AI. The current stage is owned by an
/// FSM_API handle; this host-side guard validates which explicit transition the
/// current observation is allowed to take.
/// </summary>
public sealed class ExecutiveController : IStateContext, IDisposable
{
    public const string FsmName = "SingularityBot.ExecutiveControlCycle";
    public const string ProcessingGroup = "SingularityBot.ExecutiveControlCycle";
    private const string StartState = "Start";
    private static readonly object DefinitionSync = new();
    private static int _nextContextId;

    private static readonly (ExecutiveStage Stage, string State)[] OrderedStages =
    {
        (ExecutiveStage.ExecutiveReaction, nameof(ExecutiveStage.ExecutiveReaction)),
        (ExecutiveStage.SubControllers, nameof(ExecutiveStage.SubControllers)),
        (ExecutiveStage.ExecutiveReview, nameof(ExecutiveStage.ExecutiveReview)),
        (ExecutiveStage.UnitAi, nameof(ExecutiveStage.UnitAi))
    };

    private readonly BotFsmHandle _handle;
    private readonly int _contextId = System.Threading.Interlocked.Increment(ref _nextContextId);
    private bool _disposed;

    public string Name { get; set; }
    public bool IsValid { get; set; } = true;
    public int Context_ID => _contextId;
    public uint GameLoop { get; }

    public ExecutiveStage? CurrentStage
    {
        get
        {
            var index = CurrentStageIndex;
            return index < 0 ? null : OrderedStages[index].Stage;
        }
    }

    public ExecutiveController(uint gameLoop)
    {
        GameLoop = gameLoop;
        Name = $"Executive control cycle {gameLoop}";
        EnsureDefinition();
        _handle = FsmApi.Create.CreateInstance(FsmName, this, ProcessingGroup);
    }

    /// <summary>Advances the current observation through exactly one control layer.</summary>
    public void Advance(ExecutiveStage stage)
    {
        ThrowIfDisposed();

        var currentIndex = CurrentStageIndex;
        if (currentIndex >= OrderedStages.Length - 1)
            throw new InvalidOperationException("The executive cycle is already complete.");

        var next = OrderedStages[currentIndex + 1];
        if (stage != next.Stage)
            throw new InvalidOperationException(
                $"Invalid executive control order at game loop {GameLoop}: expected {next.Stage}, received {stage}.");

        // This is a host-driven, frame-local sequence. TransitionTo is FSM_API's
        // explicit transition surface; the controller validates the legal next
        // stage, and the frame scheduler does not tick this dedicated group.
        _handle.TransitionTo(next.State);
        if (!string.Equals(_handle.CurrentState, next.State, StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"FSM_API did not accept executive transition to '{next.State}' at game loop {GameLoop}.");
    }

    /// <summary>Verifies that all four layers participated in this observation.</summary>
    public void Complete()
    {
        ThrowIfDisposed();
        if (CurrentStageIndex != OrderedStages.Length - 1)
        {
            var completedStages = CurrentStageIndex + 1;
            throw new InvalidOperationException(
                $"Executive cycle at game loop {GameLoop} ended after {CurrentStage?.ToString() ?? "no stages"}; " +
                $"{OrderedStages.Length - completedStages} control stage(s) were not executed.");
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        IsValid = false;
        FsmApi.Interaction.DestroyInstance(_handle);
    }

    private int CurrentStageIndex
    {
        get
        {
            for (var index = 0; index < OrderedStages.Length; index++)
                if (string.Equals(_handle.CurrentState, OrderedStages[index].State, StringComparison.Ordinal))
                    return index;
            return -1;
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(ExecutiveController));
    }

    private static void EnsureDefinition()
    {
        lock (DefinitionSync)
        {
            if (FsmApi.Interaction.Exists(FsmName, ProcessingGroup))
                return;

            FsmApi.Create.CreateFiniteStateMachine(
                    FsmName,
                    processRate: -1,
                    processingGroup: ProcessingGroup)
                .State(StartState, null, null, null)
                .State(nameof(ExecutiveStage.ExecutiveReaction), null, null, null)
                .State(nameof(ExecutiveStage.SubControllers), null, null, null)
                .State(nameof(ExecutiveStage.ExecutiveReview), null, null, null)
                .State(nameof(ExecutiveStage.UnitAi), null, null, null)
                .WithInitialState(StartState)
                .BuildDefinition();
        }
    }
}

public enum ExecutiveStage
{
    ExecutiveReaction,
    SubControllers,
    ExecutiveReview,
    UnitAi
}
