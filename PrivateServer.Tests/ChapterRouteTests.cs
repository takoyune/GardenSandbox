using MessagePack;
using MessagePack.Resolvers;
using PrivateServer.State;

namespace PrivateServer.Tests;

public sealed class ChapterRouteTests : IDisposable
{
    private readonly string _tempDir;

    public ChapterRouteTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "GardenRouteTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void GetUserDataObjects_FiltersEpisodesBySelectedChapterRoute()
    {
        string masterPath = Path.Combine(_tempDir, "master_data.bin");
        string savePath = Path.Combine(_tempDir, "private_save.json");

        object?[] masterObjects =
        {
            // Mtag 16: Ch. 1-3 Route A (100103) and Route B (100104)
            new object?[] { 16, new object?[] { 100103L, "Ch. 1-3", "Shine as an Ace", 3, 1, "1003", "desc", 1001L, "Meru Momozono Route", null } },
            new object?[] { 16, new object?[] { 100104L, "Ch. 1-3", "Shine for All", 3, 1, "1004", "desc", 1001L, "Nanairo Narutaki Route", null } },
            // Mtag 8: non-branching ep (100101), Route A ep (100301), Route B ep (100311)
            new object?[] { 8, new object?[] { 100101L, 100101L, "Sec. 1, Ep. 1", "New Dawn", 1 } },
            new object?[] { 8, new object?[] { 100301L, 100103L, "Sec. 3, Ep. 1", "Results A", 1 } },
            new object?[] { 8, new object?[] { 100311L, 100104L, "Sec. 3, Ep. 1", "Results B", 1 } },
            // Mtag 13: scenes for Route A and Route B
            new object?[] { 13, new object?[] { 10030101L, 100301L, 1, 1, false, "Results A", null } },
            new object?[] { 13, new object?[] { 10031101L, 100311L, 1, 1, false, "Results B", null } },
        };
        byte[] masterBytes = MessagePackSerializer.Serialize(
            new object?[] { masterObjects, "test" },
            MessagePackSerializerOptions.Standard.WithResolver(ContractlessStandardResolver.Instance));
        File.WriteAllBytes(masterPath, masterBytes);

        var store = new SaveStore(savePath, masterPath);

        // Pair discovered with default Route A
        IReadOnlyList<ChapterRoutePairDto> pairs = store.GetChapterRoutePairs();
        Assert.Single(pairs);
        Assert.Equal(100103L, pairs[0].RouteAChapterId);
        Assert.Equal(100104L, pairs[0].RouteBChapterId);
        Assert.Equal("A", pairs[0].SelectedRoute);

        // Default emits non-branching + Route A only (hides Route B)
        HashSet<long> defaultEps = ExtractEmittedEpisodeIds(store);
        Assert.Contains(100101L, defaultEps);
        Assert.Contains(100301L, defaultEps);
        Assert.DoesNotContain(100311L, defaultEps);
        Assert.Equal(10030101L, store.ResolveEffectiveSceneId(10030101L));

        // Switch to Route B -> emits non-branching + Route B only (hides Route A) and remaps sceneId
        store.SetChapterRoute(100103L, "B");
        HashSet<long> routeBEps = ExtractEmittedEpisodeIds(store);
        Assert.Contains(100101L, routeBEps);
        Assert.Contains(100311L, routeBEps);
        Assert.DoesNotContain(100301L, routeBEps);
        Assert.Equal(10031101L, store.ResolveEffectiveSceneId(10030101L));

        // Reset -> back to Route A
        store.ResetChapterRoutes();
        HashSet<long> resetEps = ExtractEmittedEpisodeIds(store);
        Assert.Contains(100301L, resetEps);
        Assert.DoesNotContain(100311L, resetEps);
        Assert.Equal(10030101L, store.ResolveEffectiveSceneId(10030101L));
    }

    private static HashSet<long> ExtractEmittedEpisodeIds(SaveStore store)
    {
        var ids = new HashSet<long>();
        foreach (object?[] entry in store.GetUserDataObjects())
        {
            if (entry.Length == 2 && Convert.ToInt32(entry[0]) == SaveStore.EpisodeObjectTag && entry[1] is object?[] row && row.Length >= 2)
            {
                ids.Add(Convert.ToInt64(row[1]));
            }
        }

        return ids;
    }
}
