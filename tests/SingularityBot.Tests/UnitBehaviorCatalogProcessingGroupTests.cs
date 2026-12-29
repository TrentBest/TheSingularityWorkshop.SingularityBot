using SingularityBot.Behavior;
using Xunit;

namespace SingularityBot.Tests;

public sealed class UnitBehaviorCatalogProcessingGroupTests
{
    [Fact]
    public void FrameProcessingGroupCatalogContainsOnlyUniqueNonBlankGroups()
    {
        var groups = UnitBehaviorCatalog.ProcessGroupsThisFrame;

        Assert.NotEmpty(groups);
        Assert.All(groups, group => Assert.False(string.IsNullOrWhiteSpace(group)));
        Assert.Equal(groups.Count, groups.Distinct(StringComparer.Ordinal).Count());
    }
}
