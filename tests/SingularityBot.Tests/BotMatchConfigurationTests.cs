using SC2APIProtocol;
using SingularityBot.Behavior;
using Xunit;

namespace SingularityBot.Tests;

public sealed class BotMatchConfigurationTests
{
    [Fact]
    public void DefaultMatchConfigurationPinsTheOnlyFullyExecutableRace()
    {
        var configuration = BotMatchConfiguration.Default;

        Assert.Equal(Race.Terran, configuration.RequestedRace);
        Assert.Equal("AcolyteLE.SC2Map", configuration.MapName);
        Assert.Equal(Race.Random, configuration.OpponentRace);
    }

    [Fact]
    public void DefaultMatchConfigurationMatchesTheCompiledTerranStrategyDefinition()
    {
        var configuration = BotMatchConfiguration.Default;
        var strategy = new AdaptiveMarineStrategy();

        Assert.Equal(Race.Terran, configuration.RequestedRace);
        Assert.Equal("Terran", strategy.Definition.Race);
    }

    [Fact]
    public void ExplicitTerranMarineModeRequestsTerranForDeterministicBaselineRuns()
    {
        var configuration = BotMatchConfiguration.ForMode("terran.marine.v1");

        Assert.Equal(Race.Terran, configuration.RequestedRace);
        Assert.Equal("AcolyteLE.SC2Map", configuration.MapName);
        Assert.Equal(Race.Random, configuration.OpponentRace);
    }

    [Fact]
    public void ExperimentalZerglingModeRequestsZergWithoutClaimingGeneralZergSupport()
    {
        var configuration = BotMatchConfiguration.ForMode("zerg.zergling.v1");

        Assert.Equal(Race.Zerg, configuration.RequestedRace);
    }

    [Fact]
    public void RemovedQueenModeCannotBeSelectedOrCompiled()
    {
        Assert.Throws<ArgumentException>(() => BotMatchConfiguration.ForMode("zerg.queen.v1"));
        Assert.Throws<ArgumentException>(() => BotDefinitionCatalog.CreateForMode("zerg.queen.v1"));
    }

    [Fact]
    public void ZergRaceDefaultSelectsTheRegisteredZerglingOpenerNotQueenMode()
    {
        var modeId = BotMatchConfiguration.DefaultModeForRace(Race.Zerg);
        var configuration = BotMatchConfiguration.ForRace(Race.Zerg);
        var definition = BotDefinitionCatalog.CreateForMode(modeId);

        Assert.Equal("zerg.zergling.v1", modeId);
        Assert.Equal(Race.Zerg, configuration.RequestedRace);
        Assert.Equal("Zerg", definition.Race);
    }

    [Fact]
    public void HostRejectsQueenModeBeforeConnectingAndPrintsAssemblyAndArgumentProvenance()
    {
        var originalOut = Console.Out;
        var originalError = Console.Error;
        using var output = new StringWriter();
        using var error = new StringWriter();

        try
        {
            Console.SetOut(output);
            Console.SetError(error);

            var exception = Assert.Throws<ArgumentException>(() =>
                global::SingularityBot.Program.Run(
                    ["--race=Zerg", "--mode=zerg.queen.v1", "--no-diagnostics"]));

            Assert.Contains("only 'zerg.zergling.v1'", exception.Message);
            Assert.Contains("Received arguments:", output.ToString());
            Assert.Contains("selected mode=zerg.queen.v1", output.ToString());
            Assert.Contains("Rejected Zerg mode mismatch", error.ToString());
            Assert.Contains("Loaded assembly:", error.ToString());
            Assert.Contains("--mode=zerg.queen.v1", error.ToString());
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }

    [Fact]
    public void ExperimentalProtossZealotModeRequestsProtoss()
    {
        var configuration = BotMatchConfiguration.ForMode("protoss.zealot.v1");
        Assert.Equal(Race.Protoss, configuration.RequestedRace);
    }
}
