using System.Text.Json;
using System.Text.Json.Nodes;

namespace SingularityBot.Behavior;

/// <summary>
/// Compiled, versioned bot definitions. The live runner selects one of these
/// factories; it never needs to read a strategy file or load executable code.
/// Editor-facing JSON remains an import/export representation of this model.
/// </summary>
public static class BotDefinitionCatalog
{
    public const string DefaultDefinitionId = "singularitybot.terran.adaptive-marine";
    public const string DefaultModeId = "terran.marine.v1";

    /// <summary>Resolves the compiled definition for a runner-selected race mode.</summary>
    public static BotDefinition CreateForMode(string modeId) => modeId switch
    {
        "terran.marine.v1" => CreateDefault(),
        "zerg.zergling.v1" => CreateZerglingOpening(),
        "zerg.queen.v1" => CreateQueenOpening(),
        "protoss.zealot.v1" => CreateProtossZealotOpening(),
        _ => throw new ArgumentException($"No compiled bot definition is registered for mode '{modeId}'.", nameof(modeId))
    };

    /// <summary>
    /// Applies a trusted race adapter to an authored definition while preserving
    /// its identity, advisor settings, goals and AI policy. The race-specific
    /// opening and strategy identity come from the registered compiled mode.
    /// </summary>
    public static BotDefinition RebindRace(BotDefinition template, SC2APIProtocol.Race race)
    {
        ArgumentNullException.ThrowIfNull(template);
        var modeId = race switch
        {
            SC2APIProtocol.Race.Terran => "terran.marine.v1",
            SC2APIProtocol.Race.Zerg => "zerg.zergling.v1",
            SC2APIProtocol.Race.Protoss => "protoss.zealot.v1",
            _ => throw new ArgumentOutOfRangeException(nameof(race), race, "Only Terran, Zerg and Protoss have registered executable modes.")
        };

        var raceDefinition = CreateForMode(modeId);
        var root = JsonNode.Parse(template.Serialize())!.AsObject();
        var raceRoot = JsonNode.Parse(raceDefinition.Serialize())!.AsObject();
        root["race"] = race.ToString();
        root["modeId"] = modeId;
        root["strategyProfile"] = raceDefinition.StrategyProfile;
        root["runtime"]!["bot"]!["race"] = race.ToString();
        root["runtime"]!["bot"]!["strategyProfile"] = raceDefinition.StrategyProfile;
        root["opening"] = raceRoot["opening"]!.DeepClone();
        if (template.RaceSelection.Policy == BotRaceSelectionPolicy.Fixed)
        {
            root["raceSelection"] = JsonSerializer.SerializeToNode(new BotRaceSelectionDefinition
            {
                Policy = BotRaceSelectionPolicy.Fixed,
                FixedRace = race,
                EligibleRaces = new[] { race }
            });
        }
        return BotDefinition.Parse(root.ToJsonString());
    }

    public static BotDefinition CreateDefault()
    {
        const string strategyProfile = "terran.marine-economy.v1";
        return new BotDefinition
        {
            SchemaVersion = 1,
            Id = DefaultDefinitionId,
            Name = "SingularityBot — Adaptive Marine Economy",
            Race = "Terran",
            ModeId = DefaultModeId,
            StrategyProfile = strategyProfile,
            Runtime = new BotManifest
            {
                SchemaVersion = 1,
                Bot = new BotManifestBotSettings
                {
                    Race = "Terran",
                    StrategyProfile = strategyProfile,
                    DeterministicScheduling = true
                },
                Advisors = new[]
                {
                    new AdvisorManifestNode
                    {
                        Id = "military", Definition = "advisor.military.v1", Enabled = true,
                        ProcessGroup = "SingularityBot.Advisor.Military", Priority = 500,
                        Settings = Settings(new { })
                    },
                    new AdvisorManifestNode
                    {
                        Id = "economy", Definition = "advisor.economy.v1", Enabled = true,
                        ProcessGroup = "SingularityBot.Advisor.Economy", Priority = 700,
                        Settings = Settings(new
                        {
                            mineralWorkersPerNode = 2,
                            gasWorkersPerRefinery = 3,
                            miningAuthority = "Custom",
                            enableMules = true,
                            muleEnergyReserve = 50,
                            mulePolicy = "PreserveScan"
                        })
                    },
                    new AdvisorManifestNode
                    {
                        Id = "research", Definition = "advisor.research.v1", Enabled = true,
                        ProcessGroup = "SingularityBot.Advisor.Research", Priority = 400,
                        Settings = Settings(new { })
                    },
                    new AdvisorManifestNode
                    {
                        Id = "base-layout", Definition = "advisor.base-layout.v1", Enabled = true,
                        ProcessGroup = "SingularityBot.Advisor.BaseLayout", Priority = 600,
                        Settings = Settings(new { })
                    },
                    new AdvisorManifestNode
                    {
                        Id = "intelligence", Definition = "advisor.intelligence.v1", Enabled = true,
                        ProcessGroup = "SingularityBot.Advisor.Intelligence", Priority = 450,
                        Settings = Settings(new
                        {
                            preserveOrbitalScanBeforeMules = true,
                            orbitalScanEnergyReserve = 50
                        })
                    }
                }
            },
            Opening = new ProductionPlanDefinition
            {
                SchemaVersion = "0.1",
                Id = "terran.safe-marine-opening",
                Name = "Safe Marine Economy Opening",
                Race = "Terran",
                Steps = new[]
                {
                    new ProductionStepDefinition("supply-depot-1", "SupplyDepot", "SCV", 1, 0, 100,
                        Lane: ProductionLane.Buildings),
                    new ProductionStepDefinition("barracks-1", "Barracks", "SCV", 1, 0, 90,
                        DependsOn: new[] { "supply-depot-1" }, Lane: ProductionLane.Buildings),
                    new ProductionStepDefinition("marine-core", "Marine", "Barracks", 60, 0, 80,
                        DependsOn: new[] { "barracks-1" }, Lane: ProductionLane.Units)
                }
            },
            DefaultGoals = new GoalActionPlanDefinition
            {
                Version = 1,
                Id = "marine-contain-and-scout",
                Name = "Marine containment and early warning",
                DefaultRole = GoalActionRole.Engage,
                ScoutCount = 0,
                ScoutSectors = new(),
                ExcludeEnemyStartSector = true,
                StutterStepEnabled = true,
                FallbackHealthFraction = 0.35f,
                EngageVisibleThreats = true
            },
            StrategyTransitions = new[]
            {
                new StrategyTransitionDefinition(
                    "prepare-for-roach-tech",
                    "terran.defend-ground-tech.v1",
                    new[]
                    {
                        new StrategyEvidenceRequirement("enemy.structure.roach-warren", "enemy",
                            0.85f, 448, RequiresObservedFact: true)
                    },
                    new[]
                    {
                        "own.production.pipeline-healthy",
                        "own.defense.coverage-available",
                        "resources.transition-affordable"
                    },
                    0.1, 448, 896)
            },
            Ai = new BotAiPolicy
            {
                Enabled = true,
                Provider = "configured-by-host",
                Model = "configured-by-host",
                MaxOnStartCalls = 1,
                MaxInMatchCalls = 3,
                TimeoutMilliseconds = 15000,
                MinimumGameLoopSpacing = 448,
                AllowedTriggers = new[]
                {
                    "opening.review",
                    "enemy.tech.unanswered",
                    "strategic.stalemate",
                    "post-scouting.reassessment"
                }
            }
        };
    }

    /// <summary>Creates a portable definition for the experimental Zergling opening.</summary>
    public static BotDefinition CreateZerglingOpening()
    {
        var root = JsonNode.Parse(CreateDefault().Serialize())!.AsObject();
        const string strategyProfile = "zerg.zergling-pressure.v1";
        root["id"] = "singularitybot.zerg.zergling-opening";
        root["name"] = "SingularityBot — Zergling Opening";
        root["race"] = "Zerg";
        root["raceSelection"] = JsonSerializer.SerializeToNode(new BotRaceSelectionDefinition
        {
            Policy = BotRaceSelectionPolicy.Fixed,
            FixedRace = SC2APIProtocol.Race.Zerg,
            EligibleRaces = new[] { SC2APIProtocol.Race.Zerg }
        });
        root["modeId"] = "zerg.zergling.v1";
        root["strategyProfile"] = strategyProfile;

        var runtimeBot = root["runtime"]!["bot"]!.AsObject();
        runtimeBot["race"] = "Zerg";
        runtimeBot["strategyProfile"] = strategyProfile;

        var opening = root["opening"]!.AsObject();
        opening["id"] = "zerg.first-zergling";
        opening["name"] = "First Zergling pair";
        opening["race"] = "Zerg";
        opening["steps"] = new JsonArray(
            JsonSerializer.SerializeToNode(new ProductionStepDefinition(
                "zergling-pair", "Zergling", "Larva", 2, 0, 100,
                Lane: ProductionLane.Units)));

        var ai = root["ai"]!.AsObject();
        ai["enabled"] = false;
        ai["maxOnStartCalls"] = 0;
        ai["maxInMatchCalls"] = 0;
        ai["allowedTriggers"] = new JsonArray();

        return BotDefinition.Parse(root.ToJsonString());
    }



    /// <summary>Creates the compiled progression definition for the Zerg Queen mode.</summary>
    public static BotDefinition CreateQueenOpening()
    {
        var root = JsonNode.Parse(CreateZerglingOpening().Serialize())!.AsObject();
        const string strategyProfile = "zerg.queen-control.v1";
        root["id"] = "singularitybot.zerg.queen-progression";
        root["name"] = "SingularityBot — Zerg Queen Progression";
        root["race"] = "Zerg";
        root["raceSelection"] = JsonSerializer.SerializeToNode(new BotRaceSelectionDefinition
        {
            Policy = BotRaceSelectionPolicy.Fixed,
            FixedRace = SC2APIProtocol.Race.Zerg,
            EligibleRaces = new[] { SC2APIProtocol.Race.Zerg }
        });
        root["modeId"] = "zerg.queen.v1";
        root["strategyProfile"] = strategyProfile;

        var runtimeBot = root["runtime"]!["bot"]!.AsObject();
        runtimeBot["race"] = "Zerg";
        runtimeBot["strategyProfile"] = strategyProfile;

        var opening = root["opening"]!.AsObject();
        opening["id"] = "zerg.queen-progression";
        opening["name"] = "Spawning Pool into Queen coverage";
        opening["race"] = "Zerg";
        opening["steps"] = new JsonArray(
            JsonSerializer.SerializeToNode(new ProductionStepDefinition(
                "spawning-pool", "SpawningPool", "Drone", 1, 0, 100,
                Lane: ProductionLane.Buildings)),
            JsonSerializer.SerializeToNode(new ProductionStepDefinition(
                "queen-coverage", "Queen", "Hatchery", 3, 0, 90,
                DependsOn: new[] { "spawning-pool" }, Lane: ProductionLane.Units)));

        var ai = root["ai"]!.AsObject();
        ai["enabled"] = false;
        ai["maxOnStartCalls"] = 0;
        ai["maxInMatchCalls"] = 0;
        ai["allowedTriggers"] = new JsonArray();
        return BotDefinition.Parse(root.ToJsonString());
    }

    /// <summary>Creates a race-bound Protoss first-unit definition.</summary>
    public static BotDefinition CreateProtossZealotOpening()
    {
        var root = JsonNode.Parse(CreateDefault().Serialize())!.AsObject();
        const string strategyProfile = "protoss.zealot-pressure.v1";
        root["id"] = "singularitybot.protoss.zealot-opening";
        root["name"] = "SingularityBot — Protoss Zealot Opening";
        root["race"] = "Protoss";
        root["raceSelection"] = JsonSerializer.SerializeToNode(new BotRaceSelectionDefinition
        {
            Policy = BotRaceSelectionPolicy.Fixed,
            FixedRace = SC2APIProtocol.Race.Protoss,
            EligibleRaces = new[] { SC2APIProtocol.Race.Protoss }
        });
        root["modeId"] = ProtossZealotOpener.Id;
        root["strategyProfile"] = strategyProfile;
        var runtimeBot = root["runtime"]!["bot"]!.AsObject();
        runtimeBot["race"] = "Protoss";
        runtimeBot["strategyProfile"] = strategyProfile;
        var opening = root["opening"]!.AsObject();
        opening["id"] = "protoss.first-zealot";
        opening["name"] = "Pylon, Gateway, first Zealot";
        opening["race"] = "Protoss";
        opening["steps"] = new JsonArray(
            JsonSerializer.SerializeToNode(new ProductionStepDefinition(
                "first-zealot", "Zealot", "Gateway", 1, 0, 100,
                Lane: ProductionLane.Units)));
        var ai = root["ai"]!.AsObject();
        ai["enabled"] = false;
        ai["maxOnStartCalls"] = 0;
        ai["maxInMatchCalls"] = 0;
        ai["allowedTriggers"] = new JsonArray();
        return BotDefinition.Parse(root.ToJsonString());
    }

    private static System.Text.Json.JsonElement Settings<T>(T value) =>
        JsonSerializer.SerializeToElement(value);
}
