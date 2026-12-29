using SC2APIProtocol;
using SingularityBot.Behavior;
using Xunit;

namespace SingularityBot.Tests;

public sealed class Sc2SubmittedActionCorrelatorTests
{
    [Fact]
    public void PrefersExactActionInstanceBeforeEquivalentCopiedCommands()
    {
        var first = BuildAction(319, 7);
        var second = BuildAction(319, 7);

        var index = Sc2SubmittedActionCorrelator.FindSubmittedActionIndex(
            new[] { first, second }, second);

        Assert.Equal(1, index);
    }

    [Fact]
    public void DoesNotGuessWhenTheSameActionInstanceAppearsInMultipleSubmissionSlots()
    {
        var duplicated = BuildAction(319, 7);

        Assert.Equal(-1, Sc2SubmittedActionCorrelator.FindSubmittedActionIndex(
            new[] { duplicated, duplicated }, duplicated));
    }

    [Fact]
    public void MatchesCopiedActionByCompleteUnitCommandIdentity()
    {
        var submitted = BuildAction(319, 7);
        var copied = BuildAction(319, 7);

        var index = Sc2SubmittedActionCorrelator.FindSubmittedActionIndex(
            new[] { submitted }, copied);

        Assert.Equal(0, index);
    }

    [Fact]
    public void DoesNotGuessWhenCopiedCommandMatchesMultipleSubmittedActions()
    {
        var first = BuildAction(319, 7);
        var second = BuildAction(319, 7);
        var copied = BuildAction(319, 7);

        Assert.Equal(-1, Sc2SubmittedActionCorrelator.FindSubmittedActionIndex(
            new[] { first, second }, copied));
    }

    [Fact]
    public void DoesNotMatchWhenAbilityOrUnitIdentityDiffers()
    {
        var submitted = BuildAction(319, 7);
        var differentAbility = BuildAction(320, 7);
        var differentUnit = BuildAction(319, 8);

        Assert.Equal(-1, Sc2SubmittedActionCorrelator.FindSubmittedActionIndex(
            new[] { submitted }, differentAbility));
        Assert.Equal(-1, Sc2SubmittedActionCorrelator.FindSubmittedActionIndex(
            new[] { submitted }, differentUnit));
    }

    [Fact]
    public void DoesNotMatchWhenExpectedActionHasNoUnitCommand()
    {
        var index = Sc2SubmittedActionCorrelator.FindSubmittedActionIndex(
            new[] { BuildAction(319, 7) }, new SC2APIProtocol.Action());

        Assert.Equal(-1, index);
    }

    private static SC2APIProtocol.Action BuildAction(int abilityId, ulong unitTag) =>
        new()
        {
            ActionRaw = new ActionRaw
            {
                UnitCommand = new ActionRawUnitCommand
                {
                    AbilityId = abilityId,
                    UnitTags = { unitTag }
                }
            }
        };
}
