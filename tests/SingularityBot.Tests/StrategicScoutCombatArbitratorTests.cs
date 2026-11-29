using SingularityBot.Behavior;
using SingularityBot.Spatial;
using Xunit;

namespace SingularityBot.Tests;

public sealed class StrategicScoutCombatArbitratorTests
{
    [Fact]
    public void YieldsScoutToCombatWhenThreatIsLocalOrCombatActionIsRequired()
    {
        var decisions = new[]
        {
            ScoutDecision(10),
            ScoutDecision(11),
            ScoutDecision(12)
        };
        var preview = new[]
        {
            new MarineTacticalDecision(10, 90, MarineTacticalAction.Withdraw, 2, 4, "outmatched"),
            new MarineTacticalDecision(11, null, MarineTacticalAction.Hold, 0, 1, "local threat despite no global focus"),
            new MarineTacticalDecision(12, 91, MarineTacticalAction.Fire, 5, 0, "in range")
        };

        var overrides = StrategicScoutCombatArbitrator.FindCombatOverrides(decisions, preview);

        Assert.Equal(new ulong[] { 10, 11, 12 }, overrides.OrderBy(tag => tag));
    }

    [Fact]
    public void KeepsScoutOnRouteWhenOnlyDistantContactIsVisible()
    {
        var overrides = StrategicScoutCombatArbitrator.FindCombatOverrides(
            [ScoutDecision(10)],
            [new MarineTacticalDecision(10, 90, MarineTacticalAction.Hold, 0, 0,
                "Visible contact is outside the bounded local defense envelope",
                IsOutsideLocalDefenseEnvelope: true)]);

        Assert.Empty(overrides);
    }

    [Fact]
    public void IgnoresRejectedAndNonScoutJobs()
    {
        var scout = ScoutDecision(10);
        var rejected = scout with { IsAccepted = false };
        var nonScout = scout with
        {
            Posting = scout.Posting with { Kind = StrategicJobKind.DefendLocation }
        };
        var preview = new[]
        {
            new MarineTacticalDecision(10, 90, MarineTacticalAction.Fire, 1, 1, "combat")
        };

        Assert.Empty(StrategicScoutCombatArbitrator.FindCombatOverrides(
            [rejected, nonScout], preview));
    }

    private static StrategicJobDecision ScoutDecision(ulong tag)
    {
        var posting = new StrategicJobPosting(
            $"scout:unit:{tag}", StrategicJobSource.Advisor,
            nameof(AdvisorDomain.Intelligence), StrategicJobKind.Scout,
            "10,10", 1, 60, 100, 100);
        return new StrategicJobDecision(posting, true, "accepted",
            new StrategicJobReservation(UnitTag: tag, TargetPoint: new MapPoint(10, 10)));
    }
}
