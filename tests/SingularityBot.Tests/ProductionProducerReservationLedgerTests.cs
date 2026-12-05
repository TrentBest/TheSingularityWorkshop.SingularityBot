using SingularityBot.Behavior;
using Xunit;

namespace SingularityBot.Tests;

public sealed class ProductionProducerReservationLedgerTests
{
    [Fact]
    public void TryReserve_IsIdempotentForSameStepAndProducer()
    {
        var ledger = new ProductionProducerReservationLedger();

        Assert.True(ledger.TryReserve("marine.core", 101));
        Assert.True(ledger.TryReserve("marine.core", 101));
        Assert.True(ledger.TryGetProducer("marine.core", out var producerTag));
        Assert.Equal(101UL, producerTag);
        Assert.True(ledger.IsReserved(101));
    }

    [Fact]
    public void TryReserve_RejectsProducerAlreadyOwnedByAnotherStep()
    {
        var ledger = new ProductionProducerReservationLedger();
        Assert.True(ledger.TryReserve("marine.core", 101));

        Assert.False(ledger.TryReserve("marauder.core", 101));

        Assert.True(ledger.TryGetProducer("marine.core", out var ownerProducer));
        Assert.Equal(101UL, ownerProducer);
        Assert.False(ledger.TryGetProducer("marauder.core", out _));
    }

    [Fact]
    public void TryReserve_ReassignsStepOnlyAfterNewProducerIsAvailable()
    {
        var ledger = new ProductionProducerReservationLedger();
        Assert.True(ledger.TryReserve("marine.core", 101));
        Assert.True(ledger.TryReserve("marauder.core", 202));

        Assert.False(ledger.TryReserve("marine.core", 202));
        Assert.True(ledger.IsReserved(101));
        Assert.True(ledger.IsReserved(202));

        Assert.True(ledger.TryReserve("marine.core", 303));
        Assert.False(ledger.IsReserved(101));
        Assert.True(ledger.IsReserved(202));
        Assert.True(ledger.IsReserved(303));
        Assert.True(ledger.TryGetProducer("marine.core", out var producerTag));
        Assert.Equal(303UL, producerTag);
    }

    [Fact]
    public void Release_WithStaleProducerTagCannotClearNewReservation()
    {
        var ledger = new ProductionProducerReservationLedger();
        Assert.True(ledger.TryReserve("marine.core", 101));
        Assert.True(ledger.TryReserve("marine.core", 202));

        Assert.False(ledger.Release("marine.core", 101));
        Assert.True(ledger.IsReserved(202));
        Assert.True(ledger.Release("marine.core", 202));
        Assert.False(ledger.IsReserved(202));
        Assert.False(ledger.TryGetProducer("marine.core", out _));
    }

    [Fact]
    public void SnapshotReservedProducerTagsIsDetached()
    {
        var ledger = new ProductionProducerReservationLedger();
        Assert.True(ledger.TryReserve("marine.core", 101));

        var snapshot = ledger.SnapshotReservedProducerTags();
        Assert.True(ledger.Release("marine.core"));

        Assert.Contains(101UL, snapshot);
        Assert.Empty(ledger.SnapshotReservedProducerTags());
    }
}
