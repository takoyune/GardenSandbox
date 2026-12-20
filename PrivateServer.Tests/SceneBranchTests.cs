using PrivateServer.Endpoints;
using PrivateServer.State;

namespace PrivateServer.Tests;

public sealed class SceneBranchTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "SceneBranchTests_" + Guid.NewGuid().ToString("N"));

    public SceneBranchTests()
    {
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
    public void SetAndResetSceneBranches_PersistsAndEmitsTag11()
    {
        string savePath = Path.Combine(_tempDir, "private_save.json");
        var store = new SaveStore(savePath);

        SceneBranchRecord first = store.SetSceneBranch(10000301L, 1000031L, 10000311L);
        Assert.Equal(1000031L, first.BranchMasterId);
        Assert.Equal(10000311L, first.SelectionId);

        // Overwrite same branchMasterId instead of duplicating
        SceneBranchRecord updated = store.SetSceneBranch(10000301L, 1000031L, 10000312L);
        Assert.Equal(first.Id, updated.Id);
        Assert.Single(store.GetSceneBranches());
        Assert.Equal(10000312L, store.GetSceneBranches()[0].SelectionId);

        // Add another branch in another scene
        store.SetSceneBranch(10000501L, 1000051L, 10000511L);
        Assert.Equal(2, store.GetSceneBranches().Count);

        // Verify Tag 11 appears in /api/data/user objects with [Id, BranchMasterId, SelectionId]
        List<object?[]> objects = store.GetUserDataObjects();
        var tag11 = objects.Where(o => Convert.ToInt32(o[0]) == 11).ToList();
        Assert.Equal(2, tag11.Count);
        var row0 = Assert.IsType<object?[]>(tag11[0][1]);
        Assert.Equal(first.Id, Convert.ToInt64(row0[0]));
        Assert.Equal(1000031L, Convert.ToInt64(row0[1]));
        Assert.Equal(10000312L, Convert.ToInt64(row0[2]));

        // Reset single scene
        int removedScene = store.ResetSceneBranches(sceneId: 10000301L);
        Assert.Equal(1, removedScene);
        Assert.Single(store.GetSceneBranches());

        // Reload from disk and verify persistence
        var reloaded = new SaveStore(savePath);
        Assert.Single(reloaded.GetSceneBranches());
        Assert.Equal(10000511L, reloaded.GetSceneBranches()[0].SelectionId);

        // Reset all
        int removedAll = reloaded.ResetSceneBranches();
        Assert.Equal(1, removedAll);
        Assert.Empty(reloaded.GetSceneBranches());
    }

    [Fact]
    public void ExtractBranchOptions_ParsesTag12SelectionMasterText()
    {
        object?[] objects =
        {
            new object?[] { 12, new object?[] { 1004042U, 100404U, "Shirona" } },
            new object?[] { 12, new object?[] { 1004041U, 100404U, "Rami" } },
            new object?[] { 8, new object?[] { 400001L, null, "Meru", "Meru's Cooking" } },
        };

        var map = ChoicesUiEndpoints.ExtractBranchOptions(objects);

        Assert.Single(map);
        Assert.Equal(2, map[100404L].Count);
        Assert.Equal(1004041L, map[100404L][0].SelectionId);
        Assert.Equal("Rami", map[100404L][0].Text);
        Assert.Equal(1004042L, map[100404L][1].SelectionId);
        Assert.Equal("Shirona", map[100404L][1].Text);
    }
}
