using System.Text.Json;
using System.Text.Json.Serialization;

namespace SingularityBot.Behavior;

/// <summary>
/// The versioned, portable definition of a SingularityBot. It composes existing
/// bot-owned plans and runtime declarations; it is not a second execution engine.
/// </summary>
public sealed class BotDefinition
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    public int SchemaVersion { get; init; } = 1;
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Race { get; init; } = "Terran";
    /// <summary>Declarative race allow-list and match-time selection policy.</summary>
    public BotRaceSelectionDefinition RaceSelection { get; init; } = new();
    /// <summary>Map-selected strategy mode; validated against Race and authoritative RaceActual.</summary>
    public string ModeId { get; init; } = "terran.marine.v1";
    public string StrategyProfile { get; init; } = string.Empty;
    public BotManifest Runtime { get; init; } = new();
    public ProductionPlanDefinition Opening { get; init; } = new();
    /// <summary>Authored worker economy and role-reservation policy.</summary>
    public WorkerAllocationPlanDefinition Workers { get; init; } = new();
    public GoalActionPlanDefinition DefaultGoals { get; init; } = new();
    public IReadOnlyList<StrategyTransitionDefinition> StrategyTransitions { get; init; } =
        Array.Empty<StrategyTransitionDefinition>();
    public BotAiPolicy Ai { get; init; } = new();

    /// <summary>Parses a strict JSON definition. Unknown properties are rejected.</summary>
    public static BotDefinition Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new ArgumentException("Bot definition JSON is required.", nameof(json));

        var definition = JsonSerializer.Deserialize<BotDefinition>(json, JsonOptions)
            ?? throw new JsonException("Bot definition JSON did not contain a definition.");
        var errors = definition.Validate();
        if (errors.Count != 0)
            throw new InvalidOperationException("Bot definition is invalid: " + string.Join(" ", errors));
        return definition;
    }

    /// <summary>Serializes the portable definition as readable JSON.</summary>
    public string Serialize() => JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>Returns deterministic, path-qualified semantic validation errors.</summary>
    public IReadOnlyList<string> Validate() => BotDefinitionValidator.Validate(this);

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNameCaseInsensitive = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            WriteIndented = true
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return options;
    }
}

/// <summary>
/// Explicit budget and trigger policy for optional model consultations.
/// Model calls are strategic interruptions, never part of the frame heartbeat.
/// </summary>
public sealed class BotAiPolicy
{
    public bool Enabled { get; init; }
    public string Provider { get; init; } = string.Empty;
    public string Model { get; init; } = string.Empty;
    public int MaxOnStartCalls { get; init; }
    public int MaxInMatchCalls { get; init; }
    public int TimeoutMilliseconds { get; init; } = 15000;
    public int MinimumGameLoopSpacing { get; init; } = 448;
    public IReadOnlyList<string> AllowedTriggers { get; init; } = Array.Empty<string>();
}

/// <summary>Validates a complete authoring artifact against the currently supported runtime.</summary>
public static class BotDefinitionValidator
{
    public static IReadOnlyList<string> Validate(BotDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var errors = new List<string>();

        if (definition.SchemaVersion != 1)
            errors.Add("$.schemaVersion: only version 1 is supported.");
        if (string.IsNullOrWhiteSpace(definition.Id) || definition.Id.Length > 128)
            errors.Add("$.id: a stable bot id of 1 to 128 characters is required.");
        if (string.IsNullOrWhiteSpace(definition.Name) || definition.Name.Length > 160)
            errors.Add("$.name: a display name of 1 to 160 characters is required.");
        var raceSelection = definition.RaceSelection;
        if (raceSelection is null)
            errors.Add("$.raceSelection: a race-selection definition is required.");
        else
        {
            if (!Enum.IsDefined(raceSelection.Policy))
                errors.Add("$.raceSelection.policy: is not a supported policy (Random, Fixed, Custom).");
            var declaredRaces = raceSelection.EligibleRaces ?? Array.Empty<SC2APIProtocol.Race>();
            var playableRaces = new[] { SC2APIProtocol.Race.Terran, SC2APIProtocol.Race.Protoss, SC2APIProtocol.Race.Zerg };
            if (declaredRaces.Count == 0 || declaredRaces.Any(race => !playableRaces.Contains(race)) ||
                declaredRaces.Distinct().Count() != declaredRaces.Count)
                errors.Add("$.raceSelection.eligibleRaces: must contain unique playable races and cannot be empty.");
            if (raceSelection.Policy == BotRaceSelectionPolicy.Fixed && !declaredRaces.Contains(raceSelection.FixedRace))
                errors.Add("$.raceSelection.fixedRace: must be included in eligibleRaces.");
            if (raceSelection.Policy == BotRaceSelectionPolicy.Custom &&
                (string.IsNullOrWhiteSpace(raceSelection.SelectorId) || raceSelection.SelectorId.Length > 128))
                errors.Add("$.raceSelection.selectorId: a stable selector id of 1 to 128 characters is required for Custom policy.");
            if (raceSelection.Policy != BotRaceSelectionPolicy.Custom && !string.IsNullOrEmpty(raceSelection.SelectorId))
                errors.Add("$.raceSelection.selectorId: is only valid for Custom policy.");
        }
        if (!Enum.TryParse<SC2APIProtocol.Race>(definition.Race, ignoreCase: false, out var configuredRace) ||
            configuredRace is not (SC2APIProtocol.Race.Terran or SC2APIProtocol.Race.Protoss or SC2APIProtocol.Race.Zerg))
            errors.Add("$.race: must be one of the supported playable races (Terran, Protoss, Zerg).");
        else
        {
            if (raceSelection?.Policy == BotRaceSelectionPolicy.Fixed &&
                raceSelection.FixedRace != configuredRace)
                errors.Add("$.raceSelection.fixedRace: must match $.race when policy is Fixed.");
            if (!BotModeCatalog.CreateDefault().TryResolveForMatch(
                new BotModeSelection(definition.ModeId), configuredRace, out _, out var modeError))
                errors.Add("$.modeId: " + modeError);
        }
        if (string.IsNullOrWhiteSpace(definition.StrategyProfile))
            errors.Add("$.strategyProfile: a strategy profile is required.");

        if (definition.Runtime is null)
            errors.Add("$.runtime: the compiled advisor manifest is required.");
        else
        {
            errors.AddRange(definition.Runtime.Validate().Select(error =>
                "$.runtime" + error.TrimStart('$')));
            if (definition.Runtime.Bot is not null)
            {
                if (!string.Equals(definition.Runtime.Bot.Race, definition.Race, StringComparison.Ordinal))
                    errors.Add("$.runtime.bot.race: must match $.race.");
                if (!string.Equals(definition.Runtime.Bot.StrategyProfile, definition.StrategyProfile, StringComparison.Ordinal))
                    errors.Add("$.runtime.bot.strategyProfile: must match $.strategyProfile.");
            }
        }

        if (definition.Opening is null)
            errors.Add("$.opening: an opening production plan is required.");
        else
        {
            errors.AddRange(ProductionPlanValidator.Validate(definition.Opening).Select(error =>
                "$.opening" + error.TrimStart('$')));
            if (!string.Equals(definition.Opening.Race, definition.Race, StringComparison.Ordinal))
                errors.Add("$.opening.race: must match $.race.");
        }

        errors.AddRange(WorkerAllocationPlanValidator.Validate(definition.Workers).Select(error =>
            "$.workers" + error.TrimStart('            errors.Add("$.defaultGoals: a default goal/action plan is required.");
        else
            errors.AddRange(definition.DefaultGoals.Validate().Select(error =>
                "$.defaultGoals" + error.TrimStart('$')));

        var transitions = definition.StrategyTransitions ?? Array.Empty<StrategyTransitionDefinition>();
        if (transitions.Count > 64)
            errors.Add("$.strategyTransitions: at most 64 transitions are allowed.");
        var transitionIds = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < transitions.Count; index++)
        {
            var transition = transitions[index];
            if (transition is null)
            {
                errors.Add($"$.strategyTransitions[{index}]: cannot be null.");
                continue;
            }
            if (!string.IsNullOrWhiteSpace(transition.Id) && !transitionIds.Add(transition.Id))
                errors.Add($"$.strategyTransitions[{index}].id: duplicate transition id '{transition.Id}'.");
            errors.AddRange(transition.Validate().Select(error =>
                $"$.strategyTransitions[{index}]: {error}"));
        }

        ValidateAiPolicy(definition.Ai, errors);
        return errors.AsReadOnly();
    }

    private static void ValidateAiPolicy(BotAiPolicy policy, List<string> errors)
    {
        if (policy is null)
        {
            errors.Add("$.ai: policy is required.");
            return;
        }

        if (policy.MaxOnStartCalls is < 0 or > 1)
            errors.Add("$.ai.maxOnStartCalls: must be between 0 and 1.");
        if (policy.MaxInMatchCalls is < 0 or > 3)
            errors.Add("$.ai.maxInMatchCalls: must be between 0 and 3.");
        if (policy.TimeoutMilliseconds is < 1000 or > 120000)
            errors.Add("$.ai.timeoutMilliseconds: must be between 1000 and 120000.");
        if (policy.MinimumGameLoopSpacing < 0)
            errors.Add("$.ai.minimumGameLoopSpacing: cannot be negative.");

        if (policy.Enabled && (string.IsNullOrWhiteSpace(policy.Provider) ||
                               string.IsNullOrWhiteSpace(policy.Model)))
            errors.Add("$.ai: enabled consultations require a provider and model identifier.");

        var triggers = policy.AllowedTriggers ?? Array.Empty<string>();
        if (triggers.Any(string.IsNullOrWhiteSpace))
            errors.Add("$.ai.allowedTriggers: trigger ids cannot be empty.");
        if (triggers.Distinct(StringComparer.Ordinal).Count() != triggers.Count)
            errors.Add("$.ai.allowedTriggers: trigger ids must be unique.");
        if (triggers.Count > 8)
            errors.Add("$.ai.allowedTriggers: at most 8 trigger ids are allowed.");
        if (policy.Enabled && policy.MaxInMatchCalls > 0 && triggers.Count == 0)
            errors.Add("$.ai.allowedTriggers: at least one explicit trigger is required when in-match consultations are enabled.");
        if (!policy.Enabled && (policy.MaxOnStartCalls != 0 || policy.MaxInMatchCalls != 0))
            errors.Add("$.ai: disabled policy must set both call budgets to zero.");
    }
}
)));

        if (definition.DefaultGoals is null)
            errors.Add("$.defaultGoals: a default goal/action plan is required.");
        else
            errors.AddRange(definition.DefaultGoals.Validate().Select(error =>
                "$.defaultGoals" + error.TrimStart('$')));

        var transitions = definition.StrategyTransitions ?? Array.Empty<StrategyTransitionDefinition>();
        if (transitions.Count > 64)
            errors.Add("$.strategyTransitions: at most 64 transitions are allowed.");
        var transitionIds = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < transitions.Count; index++)
        {
            var transition = transitions[index];
            if (transition is null)
            {
                errors.Add($"$.strategyTransitions[{index}]: cannot be null.");
                continue;
            }
            if (!string.IsNullOrWhiteSpace(transition.Id) && !transitionIds.Add(transition.Id))
                errors.Add($"$.strategyTransitions[{index}].id: duplicate transition id '{transition.Id}'.");
            errors.AddRange(transition.Validate().Select(error =>
                $"$.strategyTransitions[{index}]: {error}"));
        }

        ValidateAiPolicy(definition.Ai, errors);
        return errors.AsReadOnly();
    }

    private static void ValidateAiPolicy(BotAiPolicy policy, List<string> errors)
    {
        if (policy is null)
        {
            errors.Add("$.ai: policy is required.");
            return;
        }

        if (policy.MaxOnStartCalls is < 0 or > 1)
            errors.Add("$.ai.maxOnStartCalls: must be between 0 and 1.");
        if (policy.MaxInMatchCalls is < 0 or > 3)
            errors.Add("$.ai.maxInMatchCalls: must be between 0 and 3.");
        if (policy.TimeoutMilliseconds is < 1000 or > 120000)
            errors.Add("$.ai.timeoutMilliseconds: must be between 1000 and 120000.");
        if (policy.MinimumGameLoopSpacing < 0)
            errors.Add("$.ai.minimumGameLoopSpacing: cannot be negative.");

        if (policy.Enabled && (string.IsNullOrWhiteSpace(policy.Provider) ||
                               string.IsNullOrWhiteSpace(policy.Model)))
            errors.Add("$.ai: enabled consultations require a provider and model identifier.");

        var triggers = policy.AllowedTriggers ?? Array.Empty<string>();
        if (triggers.Any(string.IsNullOrWhiteSpace))
            errors.Add("$.ai.allowedTriggers: trigger ids cannot be empty.");
        if (triggers.Distinct(StringComparer.Ordinal).Count() != triggers.Count)
            errors.Add("$.ai.allowedTriggers: trigger ids must be unique.");
        if (triggers.Count > 8)
            errors.Add("$.ai.allowedTriggers: at most 8 trigger ids are allowed.");
        if (policy.Enabled && policy.MaxInMatchCalls > 0 && triggers.Count == 0)
            errors.Add("$.ai.allowedTriggers: at least one explicit trigger is required when in-match consultations are enabled.");
        if (!policy.Enabled && (policy.MaxOnStartCalls != 0 || policy.MaxInMatchCalls != 0))
            errors.Add("$.ai: disabled policy must set both call budgets to zero.");
    }
}


/// <summary>
/// Declarative worker-allocation policy. Role reservations name trusted runtime
/// roles; they do not contain scripts or executable strategy code.
/// </summary>
public sealed class WorkerAllocationPlanDefinition
{
    public int MineralWorkersPerNode { get; init; } = 2;
    public int GasWorkersPerRefinery { get; init; } = 3;
    public bool AllowLongDistanceMining { get; init; }
    public IReadOnlyList<WorkerRoleReservationDefinition> Reservations { get; init; } =
        Array.Empty<WorkerRoleReservationDefinition>();
}

/// <summary>A deterministic count of workers reserved for a registered role.</summary>
public sealed record WorkerRoleReservationDefinition(
    string Id,
    string RoleId,
    int Count,
    int Priority = 0);

/// <summary>Structural validation for worker allocation before runtime composition.</summary>
public static class WorkerAllocationPlanValidator
{
    private const int MaximumReservations = 32;
    private const int MaximumReservedWorkers = 200;

    public static IReadOnlyList<string> Validate(WorkerAllocationPlanDefinition plan)
    {
        var errors = new List<string>();
        if (plan is null)
            return new[] { "$: a worker allocation plan is required." };

        if (plan.MineralWorkersPerNode is < 0 or > 3)
            errors.Add("$.mineralWorkersPerNode: must be between 0 and 3.");
        if (plan.GasWorkersPerRefinery is < 0 or > 3)
            errors.Add("$.gasWorkersPerRefinery: must be between 0 and 3.");

        var reservations = plan.Reservations ?? Array.Empty<WorkerRoleReservationDefinition>();
        if (reservations.Count > MaximumReservations)
            errors.Add("$.reservations: at most 32 role reservations are allowed.");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var total = 0;
        for (var index = 0; index < reservations.Count; index++)
        {
            var reservation = reservations[index];
            if (reservation is null)
            {
                errors.Add($"$.reservations[{index}]: cannot be null.");
                continue;
            }

            if (!IsStableId(reservation.Id))
                errors.Add($"$.reservations[{index}].id: must be a stable lowercase identifier of 1 to 128 characters.");
            else if (!ids.Add(reservation.Id))
                errors.Add($"$.reservations[{index}].id: duplicate reservation id '{reservation.Id}'.");

            if (!IsStableId(reservation.RoleId))
                errors.Add($"$.reservations[{index}].roleId: must identify a registered lowercase runtime role.");

            if (reservation.Count is < 1 or > MaximumReservedWorkers)
                errors.Add($"$.reservations[{index}].count: must be between 1 and {MaximumReservedWorkers}.");
            else
                total += reservation.Count;

            if (reservation.Priority is < 0 or > 1000)
                errors.Add($"$.reservations[{index}].priority: must be between 0 and 1000.");
        }

        if (total > MaximumReservedWorkers)
            errors.Add($"$.reservations: combined worker reservations cannot exceed {MaximumReservedWorkers}.");
        return errors.AsReadOnly();
    }

    private static bool IsStableId(string value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Length <= 128 &&
        char.IsAsciiLetterLower(value[0]) &&
        value.All(character => char.IsAsciiLetterLower(character) ||
                               char.IsAsciiDigit(character) ||
                               character is '.' or '-' or '_');
}
