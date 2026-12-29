using PrivateServer.State;
using Xunit;

namespace PrivateServer.Tests;

public class JpCollabOverlayTests
{
    [Fact]
    public void Apply_WhenDisabled_IsStrictNoOp()
    {
        var objects = new List<object?>();
        bool changed = JpCollabOverlay.Apply(objects, _ => true, enabled: false);

        Assert.False(changed);
        Assert.Empty(objects);
    }

    [Fact]
    public void Apply_WhenEnabled_InjectsCollabRowsIdempotently()
    {
        var objects = new List<object?>();

        bool first = JpCollabOverlay.Apply(objects, _ => true, enabled: true);
        int countAfterFirst = objects.Count;
        bool second = JpCollabOverlay.Apply(objects, _ => true, enabled: true);

        Assert.True(first);
        Assert.True(countAfterFirst > 0);
        Assert.False(second);
        Assert.Equal(countAfterFirst, objects.Count);
    }

    [Fact]
    public void Apply_WhenOfficialEnRowExists_DoesNotOverwriteOrDuplicate()
    {
        var officialChizuru = new object?[] { 53, new object?[] { JpCollabOverlay.ChizuruCharacterMasterId, 135, true, "Official EN Title" } };
        var objects = new List<object?> { officialChizuru };

        bool changed = JpCollabOverlay.Apply(objects, _ => false, enabled: true);

        Assert.True(changed);
        var chizuruRows = objects
            .OfType<object?[]>()
            .Where(t => t.Length >= 2 && Convert.ToInt64(t[0]) == 53 && t[1] is object?[] r && Convert.ToInt64(r[0]) == JpCollabOverlay.ChizuruCharacterMasterId)
            .ToList();
        Assert.Single(chizuruRows);
        Assert.Equal("Official EN Title", ((object?[])chizuruRows[0][1]!)[3]);
    }

    [Fact]
    public void AppendSyntheticUserObjects_RespectsEnabledFlag()
    {
        var objects = new List<object?[]>();
        JpCollabOverlay.AppendSyntheticUserObjects(
            enabled: false,
            objects,
            new HashSet<long>(),
            new HashSet<long>(),
            new HashSet<long>(),
            55,
            DateTimeOffset.UtcNow);
        Assert.Empty(objects);

        JpCollabOverlay.AppendSyntheticUserObjects(
            enabled: true,
            objects,
            new HashSet<long>(),
            new HashSet<long>(),
            new HashSet<long>(),
            55,
            DateTimeOffset.UtcNow);
        Assert.Equal(33, objects.Count); // 9 chars + 9 charBases + 15 memories
        Assert.Equal(110, JpCollabOverlay.TotalOverlayRowCount);
    }

    [Fact]
    public void Apply_SkipsEventChaptersAndEpisodes_WhenEventMasterIsMissing()
    {
        var objectsWithoutEvents = new List<object?>();
        JpCollabOverlay.Apply(objectsWithoutEvents, _ => true, enabled: true);

        Assert.DoesNotContain(objectsWithoutEvents.OfType<object?[]>(),
            t => Convert.ToInt64(t[0]) == 16 && t[1] is object?[] r && (Convert.ToInt64(r[0]) == 200039L || Convert.ToInt64(r[0]) == 200040L));
        Assert.DoesNotContain(objectsWithoutEvents.OfType<object?[]>(),
            t => Convert.ToInt64(t[0]) == 8 && t[1] is object?[] r && Convert.ToInt64(r[0]) == 202001L);
        Assert.Contains(objectsWithoutEvents.OfType<object?[]>(),
            t => Convert.ToInt64(t[0]) == 8 && t[1] is object?[] r && Convert.ToInt64(r[0]) == JpCollabOverlay.Strangers2EpisodeId);

        var objectsWithEvents = new List<object?>
        {
            new object?[] { 103, new object?[] { 1038L } },
            new object?[] { 103, new object?[] { 1039L } },
        };
        JpCollabOverlay.Apply(objectsWithEvents, _ => true, enabled: true);

        Assert.Contains(objectsWithEvents.OfType<object?[]>(),
            t => Convert.ToInt64(t[0]) == 16 && t[1] is object?[] r && Convert.ToInt64(r[0]) == 200039L);
        Assert.Contains(objectsWithEvents.OfType<object?[]>(),
            t => Convert.ToInt64(t[0]) == 8 && t[1] is object?[] r && Convert.ToInt64(r[0]) == 202001L);
    }
}
