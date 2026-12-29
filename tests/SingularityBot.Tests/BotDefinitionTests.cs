using System.Text.Json;
using System.Text.Json.Nodes;
using SingularityBot.Behavior;
using SingularityBot.Spatial;
using Xunit;

namespace SingularityBot.Tests;

public sealed class BotDefinitionTests
{
    [Fact]
    public void ValidDefinition_PassesValidationAndRoundTrips()
    {
        var definition = CreateValidDefinition();

        Assert.Empty(definition.Validate());

        var parsed = BotDefinition.Parse(definition.Serialize());

        Assert.Equal(definition.Id, parsed.Id);
        Assert.Equal(definition.ModeId, parsed.ModeId);
        Assert.Equal(definition.RaceSelection.Policy, parsed.RaceSelection.Policy);
        Assert.Equal(definition.RaceSelection.EligibleRaces, parsed.RaceSelection.EligibleRaces);
        Assert.Equal(definition.Opening.Id, parsed.Opening.Id);
        Assert.Equal(1, parsed.Ai.MaxOnStartCalls);
        Assert.Equal(3, parsed.Ai.MaxInMatchCalls);
    }

    [Fact]
    public void Parse_LegacyDefinitionWithoutWorkerReservationsUsesEmptyPlan()
    {
        var json = JsonNode.Parse(CreateValidDefinition().Serialize())!.AsObject();
        json.Remove("workers");

        var parsed = BotDefinition.Parse(json.ToJsonString());

        Assert.NotNull(parsed.Workers);
        Assert.Empty(parsed.Workers.Reservations);
    }

    [Fact]
    public void WorkerAllocationPlan_RoundTripsRoleReservations()
    {
        var definition = withWorkers(CreateValidDefinition(), new WorkerAllocationPlanDefinition
        {
            Reservations = new[]
            {
                new WorkerRoleReservationDefinition("forward-team", "role.forward-operations", 8, 500),
                new WorkerRoleReservationDefinition("local-mining", "role.local-mining", 4, 700)
            }
        });

        var parsed = BotDefinition.Parse(definition.Serialize());

        Assert.Equal(2, parsed.Workers.Reservations.Count);
        Assert.Equal("role.forward-operations", parsed.Workers.Reservations[0].RoleId);
        Assert.Equal(8, parsed.Workers.Reservations[0].Count);
        Assert.Equal(4, parsed.Workers.Reservations[1].Count);

        static BotDefinition withWorkers(BotDefinition source, WorkerAllocationPlanDefinition workers) => new()
        {
            SchemaVersion = source.SchemaVersion,
            Id = source.Id,
            Name = source.Name,
            Race = source.Race,
            ModeId = source.ModeId,
            StrategyProfile = source.StrategyProfile,
            Runtime = source.Runtime,
            Opening = source.Opening,
            Workers = workers,
            DefaultGoals = source.DefaultGoals,
            StrategyTransitions = source.StrategyTransitions,
            Ai = source.Ai
        };
    }

    [Fact]
    public void WorkerAllocationPlan_RejectsInvalidAndExcessiveReservations()
    {
        var definition = CreateValidDefinition();
        var invalid = new BotDefinition
        {
            Id = definition.Id,
            Name = definition.Name,
            Race = definition.Race,
            ModeId = definition.ModeId,
            StrategyProfile = definition.StrategyProfile,
            Runtime = definition.Runtime,
            Opening = definition.Opening,
            DefaultGoals = definition.DefaultGoals,
            Ai = definition.Ai,
            Workers = new WorkerAllocationPlanDefinition
            {
                Reservations = new[]
                {
                    new WorkerRoleReservationDefinition("same", "Role.Invalid", 150),
                    new WorkerRoleReservationDefinition("same", "role.proxy-builder", 100)
                }
            }
        };

        var errors = invalid.Validate();

        Assert.Contains(errors, error => error.Contains("duplicate reservation id"));
        Assert.Contains(errors, error => error.Contains("roleId"));
        Assert.Contains(errors, error => error.Contains("combined worker reservations"));
    }

    [Fact]
    public void HostMustSelectRaceBeforeConstructingBot()
    {
        Assert.Throws<ArgumentException>(() => new global::SingularityBot.SingularityBot());
    }

    [Theory]
    [InlineData("terran.marine.v1", "Terran")]
    [InlineData("zerg.zergling.v1", "Zerg")]
    [InlineData("protoss.zealot.v1", "Protoss")]
    public void DefinitionCatalog_ResolvesEveryExecutableRaceMode(string modeId, string race)
    {
        var definition = BotDefinitionCatalog.CreateForMode(modeId);

        Assert.Equal(modeId, definition.ModeId);
        Assert.Equal(race, definition.Race);
        Assert.Empty(definition.Validate());
    }


    [Fact]
    public void QueenMode_IsNotRegisteredOrSelectable()
    {
        Assert.Throws<ArgumentException>(() => BotDefinitionCatalog.CreateForMode("zerg.queen.v1"));
        Assert.Throws<ArgumentException>(() => BotMatchConfiguration.ForMode("zerg.queen.v1"));
    }

    [Fact]
    public void CompiledDefaultDefinition_IsValidAndSelectedWithoutExternalInput()
    {
        var definition = BotDefinitionCatalog.CreateDefault();

        Assert.Empty(definition.Validate());
        Assert.Equal(BotDefinitionCatalog.DefaultDefinitionId, definition.Id);
        Assert.Equal("terran.marine.v1", definition.ModeId);
        Assert.Equal(BotRaceSelectionPolicy.Fixed, definition.RaceSelection.Policy);
        Assert.Equal(SC2APIProtocol.Race.Terran, definition.RaceSelection.FixedRace);
        Assert.Equal(60, definition.Opening.Steps
            .Where(step => step.Target.Equals("Marine", StringComparison.OrdinalIgnoreCase))
            .Max(step => step.DesiredCount));
        Assert.Equal(GoalActionRole.Engage, definition.DefaultGoals.DefaultRole);
        Assert.Equal(0, definition.DefaultGoals.ScoutCount);

        var bot = new global::SingularityBot.SingularityBot(botDefinition: definition);
        Assert.Equal(definition.Id, bot.Definition.Id);
        Assert.NotNull(bot.Manifest);
        Assert.NotNull(bot.OpeningPlan);
        Assert.Equal(2, bot.ComposedRuntime.Bundles.Count);
        Assert.Equal(BotCommandVocabulary.Actions.SetProductionTarget,
            bot.AvailableActions.Single(action => action.Name == "SetProductionTarget").Id);
        Assert.True(bot.ComposedRuntime.TryGetBundle<BotDefinitionMicroBundle>(
            BotDefinitionMicroBundle.BundleId, out var composedDefinition));
        Assert.True(composedDefinition!.IsLoaded);
    }

    [Fact]
    public void CompiledZerglingOpeningDefinition_IsValidAndComposesThroughFsmCos()
    {
        var definition = BotDefinitionCatalog.CreateZerglingOpening();

        Assert.Empty(definition.Validate());
        Assert.Equal("Zerg", definition.Race);
        Assert.Equal(SC2APIProtocol.Race.Zerg, definition.RaceSelection.FixedRace);
        Assert.Equal("zerg.zergling.v1", definition.ModeId);
        Assert.Equal("Zergling", Assert.Single(definition.Opening.Steps).Target);

        var bot = new global::SingularityBot.SingularityBot(botDefinition: definition);
        Assert.Equal(definition.Id, bot.Definition.Id);
        Assert.Equal("Zerg", bot.Manifest.Bot.Race);
        Assert.Equal(2, bot.ComposedRuntime.Bundles.Count);
    }

    [Fact]
    public void AiPolicy_RejectsMoreThanOneStartupOrThreeMatchCalls()
    {
        var definition = CreateValidDefinition();
        var tooManyStartupCalls = Copy(definition, new BotAiPolicy
        {
            Enabled = true, Provider = "test", Model = "test",
            MaxOnStartCalls = 2, MaxInMatchCalls = 3,
            AllowedTriggers = new[] { "enemy.tech.unanswered" }
        });
        var tooManyMatchCalls = Copy(definition, new BotAiPolicy
        {
            Enabled = true, Provider = "test", Model = "test",
            MaxOnStartCalls = 1, MaxInMatchCalls = 4,
            AllowedTriggers = new[] { "enemy.tech.unanswered" }
        });

        Assert.Contains(tooManyStartupCalls.Validate(), error => error.Contains("maxOnStartCalls"));
        Assert.Contains(tooManyMatchCalls.Validate(), error => error.Contains("maxInMatchCalls"));
    }

    [Fact]
    public void RuntimeIdentity_MustMatchTopLevelIdentity()
    {
        var definition = CreateValidDefinition();
        var mismatched = new BotDefinition
        {
            SchemaVersion = definition.SchemaVersion,
            Id = definition.Id,
            Name = definition.Name,
            Race = definition.Race,
            ModeId = definition.ModeId,
            StrategyProfile = "different.profile",
            Runtime = definition.Runtime,
            Opening = definition.Opening,
            DefaultGoals = definition.DefaultGoals,
            StrategyTransitions = definition.StrategyTransitions,
            Ai = definition.Ai
        };

        Assert.Contains(mismatched.Validate(), error => error.Contains("must match $.strategyProfile"));
    }

    [Fact]
    public void Definition_RejectsModeFromAnotherRace()
    {
        var source = CreateValidDefinition();
        var mismatched = new BotDefinition
        {
            SchemaVersion = source.SchemaVersion,
            Id = source.Id,
            Name = source.Name,
            Race = source.Race,
            ModeId = "zerg.zergling.v1",
            StrategyProfile = source.StrategyProfile,
            Runtime = source.Runtime,
            Opening = source.Opening,
            DefaultGoals = source.DefaultGoals,
            StrategyTransitions = source.StrategyTransitions,
            Ai = source.Ai
        };

        Assert.Contains(mismatched.Validate(), error => error.Contains("$.modeId"));
    }

    [Fact]
    public void Parse_RejectsUnknownProperties()
    {
        var json = definitionJson();
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var invalid = json.TrimEnd('}') + ", \"unexpected\": true }";

        Assert.Throws<JsonException>(() => BotDefinition.Parse(invalid));

        string definitionJson() => CreateValidDefinition().Serialize();
    }

    [Fact]
    public void SingularityBot_UsesSelectedDefinitionAndItsGoalPlan()
    {
        var definition = CreateValidDefinition();
        var bot = new global::SingularityBot.SingularityBot(botDefinition: definition);

        Assert.Same(definition, bot.Definition);
        Assert.Same(definition.Runtime, bot.Manifest);
        Assert.Same(definition.Opening, bot.OpeningPlan);
        Assert.Same(definition.DefaultGoals, bot.GoalActionPlan);
        Assert.Equal(60, bot.DesiredMarineCount);
    }

    [Fact]
    public void SingularityBot_RejectsInvalidDefinitionBeforeMatchStartup()
    {
        var invalid = new BotDefinition { Id = "invalid" };

        Assert.Throws<ArgumentException>(() =>
            new global::SingularityBot.SingularityBot(botDefinition: invalid));
    }

    [Fact]
    public void TwoCompiledStrategies_SelectDifferentPoliciesThroughTheSameEngine()
    {
        var definition = BotDefinitionCatalog.CreateDefault();
        var contain = new TestCompiledStrategy(definition, new GoalActionPlanDefinition
        {
            Id = "test.contain",
            Name = "Contain",
            DefaultRole = GoalActionRole.Contain,
            ScoutCount = 0
        });
        var engage = new TestCompiledStrategy(definition, new GoalActionPlanDefinition
        {
            Id = "test.engage",
            Name = "Engage",
            DefaultRole = GoalActionRole.Engage,
            ScoutCount = 0
        });

        var containBot = new global::SingularityBot.SingularityBot(compiledStrategy: contain);
        var engageBot = new global::SingularityBot.SingularityBot(compiledStrategy: engage);

        Assert.Equal(GoalActionRole.Contain, containBot.GoalActionPlan.DefaultRole);
        Assert.Equal(GoalActionRole.Engage, engageBot.GoalActionPlan.DefaultRole);
        Assert.False(contain.ShouldAdvanceToEnemyStart(containBot.GoalActionPlan));
        Assert.True(engage.ShouldAdvanceToEnemyStart(engageBot.GoalActionPlan));
        Assert.Equal(containBot.AvailableActions.Select(action => action.Id),
            engageBot.AvailableActions.Select(action => action.Id));
        Assert.Equal(2, containBot.ComposedRuntime.Bundles.Count);
        Assert.Equal(2, engageBot.ComposedRuntime.Bundles.Count);
        Assert.IsType<global::SingularityBot.SingularityBot>(containBot);
        Assert.IsType<global::SingularityBot.SingularityBot>(engageBot);
    }

    [Fact]
    public void SingularityBot_RejectsAmbiguousDefinitionAndStrategyInputs()
    {
        var definition = BotDefinitionCatalog.CreateDefault();
        var strategy = new TestCompiledStrategy(definition, definition.DefaultGoals);

        Assert.Throws<ArgumentException>(() =>
            new global::SingularityBot.SingularityBot(
                botDefinition: definition,
                compiledStrategy: strategy));
    }

    private sealed class TestCompiledStrategy(
        BotDefinition definition,
        GoalActionPlanDefinition initialGoalPlan) : ICompiledBotStrategy
    {
        public BotDefinition Definition { get; } = definition;

        public GoalActionPlanDefinition CreateInitialGoalPlan() => initialGoalPlan;

        public IReadOnlyList<string> ApplyGoalPolicy(
            GoalActionPlanDefinition activePlan, UnitBehaviorRuntime runtime, SpatialMap map) =>
            GoalActionPlanner.Apply(activePlan, runtime, map);

        public bool ShouldAdvanceToEnemyStart(GoalActionPlanDefinition activePlan) =>
            activePlan.DefaultRole == GoalActionRole.Engage;
    }

    [Fact]
    public void TypedCompositionGoalConfigurationTracksActiveGoalAndCanClearIt()
    {
        var bot = new global::SingularityBot.SingularityBot(
            botDefinition: BotDefinitionCatalog.CreateDefault());
        var goal = new CompositionGoalDefinition
        {
            GoalId = "typed-main-force",
            Units = [new("Marine", 20)]
        };
        var recipes = new Dictionary<string, ProductionRecipe>
        {
            ["Marine"] = new("Marine", "Barracks", 18)
        };

        var configured = bot.ConfigureCompositionGoal(goal, recipes);

        Assert.Empty(configured.Errors);
        Assert.Same(goal, bot.CompositionGoal);

        var invalidReplacement = new CompositionGoalDefinition
        {
            GoalId = "invalid-replacement",
            Units = [new("Marauder", 10)]
        };
        var rejected = bot.ConfigureCompositionGoal(invalidReplacement, recipes);

        Assert.NotEmpty(rejected.Errors);
        Assert.Same(goal, bot.CompositionGoal);

        var replacementGoal = new CompositionGoalDefinition
        {
            GoalId = "replacement-main-force",
            Units = [new("Marauder", 12)]
        };
        var replacementRecipes = new Dictionary<string, ProductionRecipe>
        {
            ["Marauder"] = new("Marauder", "Barracks", 21)
        };
        var replaced = bot.ConfigureCompositionGoal(replacementGoal, replacementRecipes);

        Assert.Empty(replaced.Errors);
        Assert.Same(replacementGoal, bot.CompositionGoal);
        Assert.DoesNotContain(bot.CurrentStrategicPlan,
            posting => posting.Owner == goal.GoalId);
        Assert.Contains(bot.CurrentStrategicPlan,
            posting => posting.Owner == replacementGoal.GoalId);
        Assert.True(bot.ClearCompositionGoal() > 0);
        Assert.Null(bot.CompositionGoal);
    }

    private static BotDefinition Copy(BotDefinition source, BotAiPolicy ai) => new()
    {
        SchemaVersion = source.SchemaVersion,
        Id = source.Id,
        Name = source.Name,
        Race = source.Race,
        ModeId = source.ModeId,
        StrategyProfile = source.StrategyProfile,
        Runtime = source.Runtime,
        Opening = source.Opening,
        Workers = source.Workers,
        DefaultGoals = source.DefaultGoals,
        StrategyTransitions = source.StrategyTransitions,
        Ai = ai
    };

    private static BotDefinition CreateValidDefinition()
    {
        using var settingsDocument = JsonDocument.Parse("{}");
        return new BotDefinition
        {
            Id = "test.bot",
            Name = "Test Bot",
            Race = "Terran",
            StrategyProfile = "terran.test.v1",
            Runtime = new BotManifest
            {
                SchemaVersion = 1,
                Bot = new BotManifestBotSettings
                {
                    Race = "Terran",
                    StrategyProfile = "terran.test.v1",
                    DeterministicScheduling = true
                },
                Advisors = new[]
                {
                    new AdvisorManifestNode
                    {
                        Id = "economy",
                        Definition = "advisor.economy.v1",
                        Enabled = true,
                        ProcessGroup = "Test.Economy",
                        Priority = 100,
                        Settings = settingsDocument.RootElement.Clone()
                    }
                }
            },
            Opening = new ProductionPlanDefinition
            {
                SchemaVersion = "0.1",
                Id = "test.opening",
                Name = "Test opening",
                Race = "Terran",
                Steps = new[]
                {
                    new ProductionStepDefinition("depot", "SupplyDepot", "SCV", 1, 0, 100, Lane: ProductionLane.Buildings)
                }
            },
            DefaultGoals = new GoalActionPlanDefinition(),
            Ai = new BotAiPolicy
            {
                Enabled = true,
                Provider = "test",
                Model = "test-model",
                MaxOnStartCalls = 1,
                MaxInMatchCalls = 3,
                AllowedTriggers = new[] { "enemy.tech.unanswered" }
            }
        };
    }
}
