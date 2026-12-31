using PrivateServer.State;

namespace PrivateServer.Tests;

public sealed class EventScheduleOverlayTests
{
    private static object?[] MakeEvent(
        long id,
        long? groupId,
        string name,
        int type,
        string? startIso,
        string? endIso,
        string? shopEndIso) =>
        new object?[]
        {
            103L,
            new object?[]
            {
                id,
                groupId,
                name,
                type,
                startIso is null ? null : new object?[] { startIso, 540 },
                endIso is null ? null : new object?[] { endIso, 540 },
                shopEndIso is null ? null : new object?[] { shopEndIso, 540 },
            },
        };

    [Fact]
    public void Apply_ShiftsSelectedEventDatesAndPreservesDurationAndOffset()
    {
        var objects = new List<object?>
        {
            MakeEvent(1L, null, "Main Quest", 1, null, null, null),
            MakeEvent(
                1000L,
                1L,
                "Flawed Stars - 1/2",
                4,
                "2025-09-05T12:00:00+00:00",
                "2025-09-16T04:59:59+00:00",
                "2025-09-22T04:59:59+00:00"),
            MakeEvent(
                9002L,
                55L,
                "Advanced Tactical Exercises",
                13,
                "2026-12-22T12:30:00+00:00",
                "2027-01-02T04:59:59+00:00",
                "2027-01-09T04:59:59+00:00"),
        };

        var reruns = new Dictionary<long, string>
        {
            [1000L] = "2026-12-31T00:00:00+00:00",
        };

        bool changed = EventScheduleOverlay.Apply(objects, reruns);
        Assert.True(changed);

        var row1000 = (object?[])((object?[])objects[1]!)[1]!;
        var s = (object?[])row1000[4]!;
        var e = (object?[])row1000[5]!;
        var se = (object?[])row1000[6]!;

        Assert.Equal("2026-12-31T00:00:00+00:00", s[0]);
        Assert.Equal(540, s[1]);
        Assert.Equal("2027-01-10T16:59:59+00:00", e[0]);
        Assert.Equal(540, e[1]);
        Assert.Equal("2027-01-16T16:59:59+00:00", se[0]);
        Assert.Equal(540, se[1]);

        // Unselected non-story event remains untouched
        var row9002 = (object?[])((object?[])objects[2]!)[1]!;
        Assert.Equal("2026-12-22T12:30:00+00:00", ((object?[])row9002[4]!)[0]);
    }

    [Fact]
    public void Apply_WhenStoryRerunEnabled_PushesOtherStoryEventsIntoPast()
    {
        var objects = new List<object?>
        {
            MakeEvent(1015L, 16L, "Whiteout Escape - 2/2", 4, "2026-01-20T12:30:00+00:00", "2026-01-27T04:59:59+00:00", "2026-02-03T04:59:59+00:00"),
            MakeEvent(1045L, 54L, "Xmas Cheer Squad", 4, "2026-12-22T12:30:00+00:00", "2026-12-29T04:59:59+00:00", "2027-01-05T04:59:59+00:00"),
        };

        bool changed = EventScheduleOverlay.Apply(objects, new Dictionary<long, string>
        {
            [1015L] = "2026-12-31T00:00:00+00:00",
        });
        Assert.True(changed);

        var row1015 = (object?[])((object?[])objects[0]!)[1]!;
        var row1045 = (object?[])((object?[])objects[1]!)[1]!;
        Assert.Equal("2026-12-31T00:00:00+00:00", ((object?[])row1015[4]!)[0]);
        Assert.Equal("2020-01-01T00:00:00+00:00", ((object?[])row1045[4]!)[0]);
        Assert.Equal("2020-01-10T00:00:00+00:00", ((object?[])row1045[6]!)[0]);
    }

    [Fact]
    public void ExtractEvents_SkipsPermanentModesWithoutTimestamps()
    {
        var objects = new List<object?>
        {
            MakeEvent(1L, null, "Main Quest", 1, null, null, null),
            MakeEvent(1000L, 1L, "Flawed Stars - 1/2", 4, "2025-09-05T12:00:00+00:00", "2025-09-16T04:59:59+00:00", null),
        };

        IReadOnlyList<EventScheduleInfo> list = EventScheduleOverlay.ExtractEvents(objects);
        Assert.Single(list);
        Assert.Equal(1000L, list[0].EventId);
        Assert.Equal("Flawed Stars - 1/2", list[0].Name);
    }

    [Fact]
    public void ExtractAndApply_SupportsMessagePackDateTimeTimestamps()
    {
        var objects = new List<object?>
        {
            new object?[]
            {
                103L,
                new object?[]
                {
                    9002L,
                    55L,
                    "Advanced Tactical Exercises",
                    13,
                    new object?[] { new DateTime(2026, 12, 22, 12, 30, 0, DateTimeKind.Utc), 540 },
                    new object?[] { new DateTime(2027, 1, 2, 4, 59, 59, DateTimeKind.Utc), 540 },
                    null,
                },
            },
        };

        IReadOnlyList<EventScheduleInfo> list = EventScheduleOverlay.ExtractEvents(objects);
        Assert.Single(list);
        Assert.Equal(9002L, list[0].EventId);

        bool changed = EventScheduleOverlay.Apply(objects, new Dictionary<long, string>
        {
            [9002L] = "2026-12-31T00:00:00+00:00",
        });
        Assert.True(changed);
        var row = (object?[])((object?[])objects[0]!)[1]!;
        var startPair = (object?[])row[4]!;
        Assert.IsType<DateTime>(startPair[0]);
        Assert.Equal(new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc), startPair[0]);
    }

    [Fact]
    public void Apply_WhenCharacterRerunEnabled_ActivatesClosestMatchingGachaBanner()
    {
        var objects = new List<object?>
        {
            MakeEvent(2005L, 10L, "Evi Leenhardt", 7, "2025-10-22T05:00:00+00:00", "2025-10-28T04:59:59+00:00", null),
            new object?[]
            {
                121L,
                new object?[]
                {
                    20008L, 2, "New Character Pickup Recruit - Evi Leenhardt", "",
                    new object?[] { "2025-10-20T12:30:00+00:00", 540 },
                    new object?[] { "2025-11-04T04:59:59+00:00", 540 },
                },
            },
            new object?[]
            {
                121L,
                new object?[]
                {
                    20056L, 2, "New Character Pickup Recruit - Evi Leenhardt", "",
                    new object?[] { "2026-11-10T12:30:00+00:00", 540 },
                    new object?[] { "2026-11-24T04:59:59+00:00", 540 },
                },
            },
        };

        bool changed = EventScheduleOverlay.Apply(objects, new Dictionary<long, string>
        {
            [2005L] = "2026-12-31T00:00:00+00:00",
        });
        Assert.True(changed);

        var g20008 = (object?[])((object?[])objects[1]!)[1]!;
        var g20056 = (object?[])((object?[])objects[2]!)[1]!;
        Assert.Equal("2026-12-31T00:00:00+00:00", ((object?[])g20008[4]!)[0]);
        Assert.Equal("2026-11-10T12:30:00+00:00", ((object?[])g20056[4]!)[0]);
    }

    [Fact]
    public void SaveStore_PersistsAndClearsEventReruns()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"gs_event_rerun_{Guid.NewGuid():N}.json");
        try
        {
            var store = new SaveStore(tmp);
            var start = new DateTimeOffset(2026, 12, 31, 0, 0, 0, TimeSpan.Zero);
            store.SetEventRerun(1000L, start);

            var reloaded = new SaveStore(tmp);
            IReadOnlyDictionary<long, string> reruns = reloaded.GetEventReruns();
            Assert.True(reruns.ContainsKey(1000L));
            Assert.Equal("2026-12-31T00:00:00+00:00", reruns[1000L]);

            reloaded.ClearEventReruns();
            Assert.Empty(new SaveStore(tmp).GetEventReruns());
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}
