#nullable enable

using SingularityBot.Observation;

namespace SingularityBot.Behavior;

/// <summary>
/// One observation-driven step in a compositional behavior. Completion and
/// eligibility are predicates over authoritative observations; the emitted
/// operation is always an atomic SC2 action intent.
/// </summary>
public sealed record Sc2CompositeActionStep(
    string Name,
    Func<NormalizedObservation, bool> IsComplete,
    Func<NormalizedObservation, Sc2AtomicActionIntent?> CreateIntent,
    Func<NormalizedObservation, bool>? CanExecute = null,
    uint RetryIntervalGameLoops = 22);

/// <summary>
/// Match-local interpreter for a sequential composition of atomic actions.
/// It advances only on observed completion, pauses on ineligible steps, and
/// retries accepted-but-unobserved commands after a bounded observation window.
/// </summary>
public sealed class Sc2CompositeActionRuntime
{
    private readonly IReadOnlyList<Sc2CompositeActionStep> _steps;
    private int _stepIndex;
    private uint? _lastSubmittedGameLoop;

    public Sc2CompositeActionRuntime(string name, IEnumerable<Sc2CompositeActionStep> steps)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("A composite action name is required.", nameof(name));
        ArgumentNullException.ThrowIfNull(steps);
        var materialized = steps.ToArray();
        if (materialized.Length == 0 || materialized.Any(step =>
                step is null || string.IsNullOrWhiteSpace(step.Name) ||
                step.IsComplete is null || step.CreateIntent is null ||
                step.RetryIntervalGameLoops == 0))
            throw new ArgumentException("Composite steps require names, predicates, intent factories and a positive retry interval.", nameof(steps));
        if (materialized.Select(step => step.Name).Distinct(StringComparer.Ordinal).Count() != materialized.Length)
            throw new ArgumentException("Composite step names must be unique.", nameof(steps));

        Name = name;
        _steps = Array.AsReadOnly(materialized);
    }

    public string Name { get; }
    public int CurrentStepIndex => _stepIndex;
    public string CurrentStepName => IsComplete ? "Complete" : _steps[_stepIndex].Name;
    public bool IsComplete => _stepIndex >= _steps.Count;
    public int StepCount => _steps.Count;

    /// <summary>Returns at most one next atom; null means waiting, ineligible or complete.</summary>
    public Sc2AtomicActionIntent? TryCreateNextIntent(NormalizedObservation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        AdvanceCompletedSteps(observation);
        if (IsComplete)
            return null;

        var step = _steps[_stepIndex];
        if (step.CanExecute is not null && !step.CanExecute(observation))
            return null;

        if (_lastSubmittedGameLoop is uint submittedAt &&
            observation.GameLoop < (ulong)submittedAt + step.RetryIntervalGameLoops)
            return null;

        var intent = step.CreateIntent(observation);
        if (intent is null)
            return null;

        _lastSubmittedGameLoop = observation.GameLoop;
        return intent;
    }

    /// <summary>A rejected action can be retried on the next observation; accepted actions await evidence.</summary>
    public void OnActionResult(bool accepted)
    {
        if (!accepted)
            _lastSubmittedGameLoop = null;
    }

    public void Reset()
    {
        _stepIndex = 0;
        _lastSubmittedGameLoop = null;
    }

    private void AdvanceCompletedSteps(NormalizedObservation observation)
    {
        while (!IsComplete && _steps[_stepIndex].IsComplete(observation))
        {
            _stepIndex++;
            _lastSubmittedGameLoop = null;
        }
    }
}
