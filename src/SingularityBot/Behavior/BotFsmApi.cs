#nullable enable annotations
using System;
using System.Collections.Generic;
using TheSingularityWorkshop.FSM_API;
using IntegerFsmApi = TheSingularityWorkshop.FSM_API.IntegerBacked.FsmApi;
using IntegerFsmBuilder = TheSingularityWorkshop.FSM_API.IntegerBacked.FSMBuilderInt;
using IntegerFsmHandle = TheSingularityWorkshop.FSM_API.IntegerBacked.FSMHandleInt;

namespace SingularityBot.Behavior;

/// <summary>
/// Bot-side authoring adapter over FSM_API's native integer-backed runtime.
/// Human-readable definition, state, and processing-group names are translated
/// at the boundary; runtime definitions, handles, transitions, and updates use
/// integer identities only.
/// </summary>
public static class BotFsmApi
{
    public const string AnyStateIdentifier = "__ANY_STATE__";

    private static readonly object Sync = new();
    private static readonly Dictionary<string, int> FsmIds = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, int> ProcessingGroupIds = new(StringComparer.Ordinal);
    private static readonly Dictionary<int, IReadOnlyDictionary<int, string>> StateNames = new();
    private static readonly Dictionary<int, IReadOnlyDictionary<string, int>> StateIds = new();
    private static int _nextFsmId;
    private static int _nextProcessingGroupId;

    private static int GetFsmId(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("An FSM name is required.", nameof(name));

        lock (Sync)
        {
            if (FsmIds.TryGetValue(name, out var id))
                return id;

            id = _nextFsmId++;
            FsmIds.Add(name, id);
            return id;
        }
    }

    private static int GetProcessingGroupId(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("A processing-group name is required.", nameof(name));

        lock (Sync)
        {
            if (ProcessingGroupIds.TryGetValue(name, out var id))
                return id;

            id = _nextProcessingGroupId++;
            ProcessingGroupIds.Add(name, id);
            return id;
        }
    }

    internal static void RegisterStateNames(int fsmId, Dictionary<int, string> names, Dictionary<string, int> ids)
    {
        lock (Sync)
        {
            StateNames[fsmId] = new Dictionary<int, string>(names);
            StateIds[fsmId] = new Dictionary<string, int>(ids, StringComparer.Ordinal);
        }
    }

    private static IReadOnlyDictionary<int, string> GetStateNames(int fsmId)
    {
        lock (Sync)
        {
            return StateNames.TryGetValue(fsmId, out var names)
                ? names
                : new Dictionary<int, string>();
        }
    }

    private static IReadOnlyDictionary<string, int> GetStateIds(int fsmId)
    {
        lock (Sync)
        {
            return StateIds.TryGetValue(fsmId, out var ids)
                ? ids
                : new Dictionary<string, int>(StringComparer.Ordinal);
        }
    }

    public static class Create
    {
        public static int CreateProcessingGroup(string name) => GetProcessingGroupId(name);

        public static BotFsmBuilder CreateFiniteStateMachine(
            string fsmName,
            int processRate = 0,
            string processingGroup = "Update")
        {
            return new BotFsmBuilder(
                fsmName,
                GetFsmId(fsmName),
                processRate,
                GetProcessingGroupId(processingGroup));
        }

        public static BotFsmHandle CreateInstance(
            string fsmName,
            IStateContext context,
            string processingGroup = "Update")
        {
            var fsmId = GetFsmId(fsmName);
            var expectedGroupId = GetProcessingGroupId(processingGroup);
            var definition = IntegerFsmApi.Interaction.GetDefinition(fsmId);

            if (definition == null)
                throw new InvalidOperationException($"FSM definition '{fsmName}' has not been registered.");
            if (definition.ProcessingGroupID != expectedGroupId)
                throw new InvalidOperationException(
                    $"FSM definition '{fsmName}' belongs to processing group ID {definition.ProcessingGroupID}, not '{processingGroup}'.");

            var handle = IntegerFsmApi.Create.CreateInstance(fsmId, context);
            return new BotFsmHandle(handle, GetStateNames(fsmId), GetStateIds(fsmId));
        }
    }

    public static class Interaction
    {
        public static bool Exists(string fsmName, string processingGroup)
        {
            var definition = IntegerFsmApi.Interaction.GetDefinition(GetFsmId(fsmName));
            return definition != null &&
                   definition.ProcessingGroupID == GetProcessingGroupId(processingGroup);
        }

        public static void Update(string processingGroup) =>
            IntegerFsmApi.Interaction.Update(GetProcessingGroupId(processingGroup));

        /// <summary>
        /// Diagnostic/test-only escape hatch for isolated global-tick probes.
        /// Live match execution must use the host-owned, group-scoped frame schedule.
        /// </summary>
        internal static void UpdateAll() => IntegerFsmApi.Interaction.UpdateAll();

        public static bool DestroyInstance(BotFsmHandle handle) =>
            handle != null && IntegerFsmApi.Interaction.DestroyInstance(handle.Inner);
    }
}

/// <summary>
/// Readable FSM definition builder that compiles names to compact integer IDs
/// before registering the definition with FSM_API's integer runtime.
/// </summary>
public sealed class BotFsmBuilder
{
    private readonly string _fsmName;
    private readonly int _fsmId;
    private readonly IntegerFsmBuilder _builder;
    private readonly Dictionary<string, int> _stateIds = new(StringComparer.Ordinal);
    private readonly Dictionary<int, string> _stateNames = new();
    private int _nextStateId;

    internal BotFsmBuilder(string fsmName, int fsmId, int processRate, int processingGroupId)
    {
        _fsmName = fsmName ?? throw new ArgumentNullException(nameof(fsmName));
        _fsmId = fsmId;
        _builder = new IntegerFsmBuilder(fsmId, processRate, processingGroupId);
    }

    public BotFsmBuilder State(
        string name,
        Action<IStateContext> onEnter = null,
        Action<IStateContext> onUpdate = null,
        Action<IStateContext> onExit = null)
    {
        var stateId = GetStateId(name);
        Action<IStateContext> loggedOnEnter = context =>
        {
            Console.WriteLine(
                $"[FSM] ENTER fsm={_fsmName} id={_fsmId} state={name} context={context?.Name ?? "null"}.");
            onEnter?.Invoke(context);
        };
        _builder.State(stateId, loggedOnEnter, onUpdate, onExit);
        return this;
    }

    public BotFsmBuilder Transition(
        string fromState,
        string toState,
        Func<IStateContext, bool> condition)
    {
        var toId = GetStateId(toState);
        if (string.Equals(fromState, BotFsmApi.AnyStateIdentifier, StringComparison.Ordinal))
            _builder.AnyTransition(toId, condition);
        else
            _builder.Transition(GetStateId(fromState), toId, condition);

        return this;
    }

    public BotFsmBuilder WithInitialState(string stateName)
    {
        _builder.WithInitialState(GetStateId(stateName));
        return this;
    }

    public void BuildDefinition()
    {
        var definition = _builder.BuildDefinition();
        IntegerFsmApi.Create.RegisterDefinition(definition);
        BotFsmApi.RegisterStateNames(_fsmId, _stateNames, _stateIds);
    }

    private int GetStateId(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("A state name is required.", nameof(name));
        if (_stateIds.TryGetValue(name, out var id))
            return id;

        id = _nextStateId++;
        _stateIds.Add(name, id);
        _stateNames.Add(id, name);
        return id;
    }
}

public sealed class BotFsmHandle
{
    private readonly IReadOnlyDictionary<int, string> _stateNames;
    private readonly IReadOnlyDictionary<string, int> _stateIds;

    internal IntegerFsmHandle Inner { get; }

    internal BotFsmHandle(
        IntegerFsmHandle inner,
        IReadOnlyDictionary<int, string> stateNames,
        IReadOnlyDictionary<string, int> stateIds)
    {
        Inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _stateNames = stateNames ?? throw new ArgumentNullException(nameof(stateNames));
        _stateIds = stateIds ?? throw new ArgumentNullException(nameof(stateIds));
    }

    public int Id => Inner.Id;
    public int CurrentStateID => Inner.CurrentStateID;
    public bool IsValid => Inner.IsValid;
    public IStateContext Context => Inner.Context;

    public void TransitionTo(string stateName)
    {
        if (string.IsNullOrWhiteSpace(stateName))
            throw new ArgumentException("A state name is required.", nameof(stateName));
        if (!_stateIds.TryGetValue(stateName, out var stateId))
            throw new ArgumentException($"State '{stateName}' is not defined for FSM {Inner.FSM_ID}.", nameof(stateName));
        Inner.TransitionTo(stateId);
    }

    public void TransitionTo(int stateId) => Inner.TransitionTo(stateId);

    public string CurrentState =>
        _stateNames.TryGetValue(Inner.CurrentStateID, out var name)
            ? name
            : Inner.CurrentStateID.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
