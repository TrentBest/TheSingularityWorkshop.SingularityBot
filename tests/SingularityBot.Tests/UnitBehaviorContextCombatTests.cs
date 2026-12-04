using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class UnitBehaviorContextCombatTests
{
    [Fact]
    public void AppliesObservedWeaponCooldownToCombatContext()
    {
        var context = new UnitBehaviorContext(7, "Marine:7", "Marine", false, _ => { });
        var facts = new UnitObservationFacts(
            7, 48, "Marine", 1, UnitAlliance.Self, UnitVisibility.Visible,
            45, 45, 0, 0, 1, 12, 12, true,
            false, false, false, false, false, 100)
        {
            WeaponCooldownRemaining = 3.5f
        };

        context.Apply(facts);

        Assert.Equal(3.5f, context.WeaponCooldownRemaining);
    }

    [Fact]
    public void DoesNotReplaceLastKnownCooldownWhenUnitIsNotLiveVisible()
    {
        var context = new UnitBehaviorContext(7, "Marine:7", "Marine", false, _ => { });
        var visible = new UnitObservationFacts(
            7, 48, "Marine", 1, UnitAlliance.Self, UnitVisibility.Visible,
            45, 45, 0, 0, 1, 12, 12, true,
            false, false, false, false, false, 100)
        {
            WeaponCooldownRemaining = 2.0f
        };
        context.Apply(visible);

        context.Apply(visible with
        {
            Visibility = UnitVisibility.Snapshot,
            GameLoop = 110,
            WeaponCooldownRemaining = 0
        });

        Assert.Equal(2.0f, context.WeaponCooldownRemaining);
    }
    [Fact]
    public void AppliesCollisionRadiusOnlyWhenCapturedOnLiveObservation()
    {
        var context = new UnitBehaviorContext(8, "Marine:8", "Marine", false, _ => { });
        var observed = new UnitObservationFacts(
            8, 48, "Marine", 1, UnitAlliance.Self, UnitVisibility.Visible,
            45, 45, 0, 0, 1, 12, 12, true,
            false, false, false, false, false, 100)
        {
            CollisionRadius = 0.375f,
            CapturedFields = ObservationFields.CollisionRadius
        };

        context.Apply(observed);
        Assert.True(context.HasCollisionRadiusEvidence);
        Assert.Equal(0.375f, context.CollisionRadius);

        context.Apply(observed with
        {
            CollisionRadius = 0,
            CapturedFields = ObservationFields.Position,
            GameLoop = 101
        });
        Assert.Equal(0.375f, context.CollisionRadius);
        Assert.True(context.HasCollisionRadiusEvidence);
    }

    [Fact]
    public void CollisionRadiusEvidenceRejectsNonFiniteOrNegativeValues()
    {
        var context = new UnitBehaviorContext(9, "Marine:9", "Marine", false, _ => { });
        var observed = new UnitObservationFacts(
            9, 48, "Marine", 1, UnitAlliance.Self, UnitVisibility.Visible,
            45, 45, 0, 0, 1, 12, 12, true,
            false, false, false, false, false, 100)
        {
            CollisionRadius = float.NaN,
            CapturedFields = ObservationFields.CollisionRadius
        };

        context.Apply(observed);
        Assert.False(context.HasCollisionRadiusEvidence);
    }

    [Fact]
    public void IdleWorkerCandidateRequiresVisibleWorkerAndCapturedEmptyOrders()
    {
        var context = new UnitBehaviorContext(17, "SCV:17", "SCV", true, _ => { });
        var facts = new UnitObservationFacts(
            17, 45, "SCV", 1, UnitAlliance.Self, UnitVisibility.Visible,
            45, 45, 0, 0, 1, 12, 12, true,
            false, false, false, false, false, 100)
        {
            CapturedFields = ObservationFields.HasOrders,
            HasOrders = false
        };

        Assert.False(context.IsIdleWorkerCandidate);
        context.Apply(facts);
        Assert.True(context.IsIdleWorkerCandidate);

        context.Apply(facts with { HasOrders = true, GameLoop = 101 });
        Assert.False(context.IsIdleWorkerCandidate);

        context.Apply(facts with { Visibility = UnitVisibility.Snapshot, HasOrders = false, GameLoop = 102 });
        Assert.False(context.IsIdleWorkerCandidate);
    }

    [Fact]
    public void IdleWorkerCandidateIsNotInferredWhenOrderEvidenceWasNotCaptured()
    {
        var context = new UnitBehaviorContext(18, "SCV:18", "SCV", true, _ => { });
        var facts = new UnitObservationFacts(
            18, 45, "SCV", 1, UnitAlliance.Self, UnitVisibility.Visible,
            45, 45, 0, 0, 1, 12, 12, true,
            false, false, false, false, false, 100)
        {
            CapturedFields = ObservationFields.Position,
            HasOrders = false
        };

        context.Apply(facts);
        Assert.False(context.IsIdleWorkerCandidate);
    }

}
