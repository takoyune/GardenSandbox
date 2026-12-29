using PrivateServer.State;
using Xunit;

namespace PrivateServer.Tests;

public class TalkCallTests
{
    [Fact]
    public void PopulateFromObjects_PopulatesTalksFromMtag94_AndPreservesFinishedState()
    {
        var profile = SaveProfile.CreateSyntheticDefault();
        profile.Talks.Add(new TalkRecord(1002011L, 1002011L, IsFinish: true));

        var masterObjects = new object?[]
        {
            new object?[] { UnlockAllBuilder.MasterTalkTag, new object?[] { 1002011L, 100201L, 100001L, "What's For Lunch?" } },
            new object?[] { UnlockAllBuilder.MasterTalkTag, new object?[] { 1003011L, 100301L, 100002L, "Next Session" } },
            new object?[] { UnlockAllBuilder.MasterTalkTag, new object?[] { 1003011L, 100301L, 100002L, "Duplicate" } },
        };

        UnlockAllBuilder.PopulateFromObjects(profile, masterObjects);

        Assert.Equal(2, profile.Talks.Count);
        Assert.Contains(profile.Talks, t => t.TalkMasterId == 1002011L && t.IsFinish);
        Assert.Contains(profile.Talks, t => t.TalkMasterId == 1003011L && !t.IsFinish);
    }

    [Fact]
    public void PopulateFromObjects_SkipsTalksWhoseCharacterMasterIsMissing()
    {
        var profile = SaveProfile.CreateSyntheticDefault();
        profile.Talks.Add(new TalkRecord(1353011L, 1353011L, IsFinish: false));

        var masterObjects = new object?[]
        {
            new object?[] { UnlockAllBuilder.MasterCharacterTag, new object?[] { 100201L } },
            new object?[] { UnlockAllBuilder.MasterTalkTag, new object?[] { 1002011L, 100201L, 100001L, "Valid", false, 100201L } },
            new object?[] { UnlockAllBuilder.MasterTalkTag, new object?[] { 1353011L, 135301L, 100002L, "Stripped Collab", false, 135301L } },
        };

        UnlockAllBuilder.PopulateFromObjects(profile, masterObjects);

        Assert.Single(profile.Talks);
        Assert.Equal(1002011L, profile.Talks[0].TalkMasterId);
    }

    [Fact]
    public void SaveStore_MarkTalkFinished_EmitsTag96AndPersists()
    {
        string tempSave = Path.Combine(Path.GetTempPath(), $"gs_talk_{Guid.NewGuid():N}.json");
        try
        {
            var store = new SaveStore(tempSave);
            TalkRecord rec = store.MarkTalkFinished(1143011L);

            Assert.Equal(1143011L, rec.TalkMasterId);
            Assert.True(rec.IsFinish);

            var objects = store.GetUserDataObjects();
            var talkObjs = objects
                .Where(o => o.Length >= 2 && Convert.ToInt32(o[0]) == SaveStore.TalkObjectTag)
                .ToList();
            Assert.Contains(talkObjs, o =>
                o[1] is object?[] row &&
                row.Length == 3 &&
                Convert.ToInt64(row[0]) == 1143011L &&
                Convert.ToInt64(row[1]) == 1143011L &&
                row[2] is bool b && b);

            var reloaded = new SaveStore(tempSave);
            var reloadedTalks = reloaded.GetUserDataObjects()
                .Where(o => o.Length >= 2 && Convert.ToInt32(o[0]) == SaveStore.TalkObjectTag)
                .ToList();
            Assert.Single(reloadedTalks);
        }
        finally
        {
            if (File.Exists(tempSave))
            {
                File.Delete(tempSave);
            }
        }
    }
}
