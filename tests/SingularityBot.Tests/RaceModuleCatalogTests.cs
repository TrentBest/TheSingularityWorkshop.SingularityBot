using SC2APIProtocol;
using SingularityBot.Behavior;
using Xunit;

namespace SingularityBot.Tests;

public sealed class RaceModuleCatalogTests
{
    [Theory]
    [InlineData(Race.Terran, "sc2.race.terran.v1", RaceModuleExecutionMode.LegacyTerranRuntime, true)]
    [InlineData(Race.Protoss, "sc2.race.protoss.zealot-opener.v1", RaceModuleExecutionMode.ExperimentalOpener, true)]
    [InlineData(Race.Zerg, "sc2.race.zerg.experimental-opener.v1", RaceModuleExecutionMode.ExperimentalOpener, true)]
    public void DefaultCatalog_RegistersEveryPlayableRaceWithExplicitExecutionMode(
        Race race, string expectedId, RaceModuleExecutionMode expectedMode, bool canIssueActions)
    {
        var catalog = RaceModuleCatalog.CreateDefault();

        Assert.True(catalog.TryResolve(race, out var module));
        Assert.Equal(expectedId, module.Id);
        Assert.Equal(expectedMode, module.ExecutionMode);
        Assert.Equal(canIssueActions, module.CanIssueGameplayActions);
        Assert.NotEmpty(module.Capabilities);
        Assert.False(string.IsNullOrWhiteSpace(module.Status));
    }

    [Fact]
    public void ExecutableRaces_ContainsOnlyRacesWithLiveGameplayPaths()
    {
        var catalog = RaceModuleCatalog.CreateDefault();

        Assert.Equal(new[] { Race.Terran, Race.Zerg, Race.Protoss }, catalog.ExecutableRaces);
        Assert.Equal(new[] { Race.Terran }, catalog.RaceSelectionEligibleRaces);
    }

    [Theory]
    [InlineData(Race.Terran, RaceModuleExecutionMode.LegacyTerranRuntime, true)]
    [InlineData(Race.Protoss, RaceModuleExecutionMode.ExperimentalOpener, false)]
    [InlineData(Race.Zerg, RaceModuleExecutionMode.ExperimentalOpener, false)]
    public void SharedLegacyHostPath_IsLimitedToTheAuditedTerranRuntime(
        Race race, RaceModuleExecutionMode executionMode, bool expected)
    {
        var catalog = RaceModuleCatalog.CreateDefault();

        Assert.True(catalog.TryResolve(race, out var module));
        Assert.Equal(executionMode, module.ExecutionMode);
        Assert.Equal(expected, module.CanEnterSharedHostPath);
    }

    [Fact]
    public void DefaultCatalog_DoesNotPretendRandomRaceIsAPlayableModule()
    {
        var catalog = RaceModuleCatalog.CreateDefault();

        Assert.False(catalog.TryResolve(Race.Random, out _));
    }

    [Fact]
    public void ProtossOpenerDeclaresRaceSpecificCapabilityNamespaces()
    {
        var catalog = RaceModuleCatalog.CreateDefault();

        Assert.True(catalog.TryResolve(Race.Protoss, out var protoss));
        Assert.Contains("units.protoss", protoss.Capabilities);
        Assert.Contains("production.protoss", protoss.Capabilities);
        Assert.Contains("Pylon", protoss.Status);
        Assert.Contains("first Zealot", protoss.Status);
    }

    [Fact]
    public void ZergExperimentalOpenerDoesNotClaimFullRaceSupport()
    {
        var catalog = RaceModuleCatalog.CreateDefault();

        Assert.True(catalog.TryResolve(Race.Zerg, out var zerg));
        Assert.Contains("opening.zergling-pair", zerg.Capabilities);
        Assert.DoesNotContain("economy.zerg", zerg.Capabilities);
        Assert.Contains("follow-on composition remain pending", zerg.Status);
        Assert.Contains("Queen Inject lane is now integrated", zerg.Status);
        Assert.Contains("sustained Queen production", zerg.Status);
    }
}
