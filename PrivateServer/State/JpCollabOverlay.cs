namespace PrivateServer.State;

/// <summary>
/// Isolated, opt-in overlay for JP-ahead collab entries stripped from EN master_data.bin.
/// When disabled (default), every entry point is a strict no-op.
/// When enabled, entries are injected in memory ONLY if EN does not already ship the same (tag, id),
/// so official EN collab releases automatically take precedence with zero conflicts.
/// </summary>
public static class JpCollabOverlay
{
    public const long ChizuruCharacterMasterId = 135301L;
    public const long ChizuruCharacterBaseId = 135L;
    public const long ChizuruMemoryId = 20048L;
    public const long ChizuruEpisodeId = 400058L;

    public const long Strangers2MemoryId = 10015L;
    public const long Strangers2EpisodeId = 500024L;

    public sealed record CollabEntryInfo(string Id, string Kind, string Label, string Notes);

    public static IReadOnlyList<CollabEntryInfo> Entries { get; } =
    [
        new("135301", "Character", "Chizuru Sakaki [Domestic Leader]", "Muv-Luv Alternative collab (Mtag 41/53/17/141/37/8/183)"),
        new("500024", "Memory Story", "STRANGERS II — Unforgettable", "Muv-Luv Alternative collab (Memory 10015, Gallery 2030)"),
    ];

    public static bool Apply(List<object?> objects, Func<long, bool> hasEpisodeScenes, bool enabled)
    {
        if (!enabled)
        {
            return false;
        }

        var existing = new HashSet<(long Tag, long Id)>();
        foreach (object? entry in objects)
        {
            if (entry is object?[] tagged && tagged.Length >= 2 &&
                tagged[1] is object?[] row && row.Length >= 1 &&
                TryToLong(tagged[0], out long tag) && TryToLong(row[0], out long id))
            {
                existing.Add((tag, id));
            }
        }

        bool changed = false;

        void AddIfMissing(long tag, object?[] row)
        {
            if (TryToLong(row[0], out long id) && existing.Add((tag, id)))
            {
                objects.Add(new object?[] { (int)tag, row });
                changed = true;
            }
        }

        // STRANGERS II - Unforgettable (500024)
        if (hasEpisodeScenes(Strangers2EpisodeId))
        {
            AddIfMissing(37, [Strangers2MemoryId, 1, "Unforgettable", "I'd like to learn more about MGs.\nThey look a lot like TSFs, though there seem to be plenty of differences.", "10018", Array.Empty<object?>(), true]);
            AddIfMissing(8, [Strangers2EpisodeId, null, "STRANGERS II", "Unforgettable", 21L, null, null, Strangers2MemoryId, null, null, null, null]);
            AddIfMissing(183, [2030L, 1030L, Strangers2EpisodeId, true, "s200016", null]);
        }

        // Chizuru Sakaki [Domestic Leader] (135301) - Muv-Luv Alternative collab
        AddIfMissing(41, [ChizuruCharacterBaseId, "Chizuru Sakaki", "Sakaki Chizuru", 1, 802, 8, "---", "A girl met inside the Maze who calls herself a Surface Pilot. She pilots a humanoid weapon called a TSF, similar to an MG. A strict, soldier-like leader who values discipline and orders, often clashing with the free-spirited Ayamine.", 5, 5, "135", "Unknown", "---", "157", 2, true]);
        AddIfMissing(53, [ChizuruCharacterMasterId, 135, true, "Domestic Leader", 1, 5, 1, 4, "135301", "135301s", 135301, 2, 2, 4, 3, 4, 3, 2, 1211, 24237, 730, 14613, 544, 10880, 392, 714, 0.10000000149011612, 0.10000000149011612, 300, 182, 135, 2, 0.0, "135301", null, 5253, 99689, 1, 3, "20012", true, null]);
        AddIfMissing(17, [40058L, 5, 3, "Chizuru Sakaki [Domestic Leader] Style Card", "An item required to Limit Break a student.", 999999999, false, null, 0, null, "40058", null, 1057, null, null]);
        AddIfMissing(141, [58L, 40058, 135301]);
        AddIfMissing(37, [ChizuruMemoryId, 2, "Memory Stride", "Wake up, Shirogane!\nWe're already way past our promised time!", "135301", new object?[] { new object?[] { null, 135, null, 0, 0, null, 0, 400130, true }, new object?[] { null, null, null, 4, 0, null, 0, 400133, true } }, true]);

        if (hasEpisodeScenes(ChizuruEpisodeId))
        {
            AddIfMissing(8, [ChizuruEpisodeId, null, "Chizuru Sakaki [Domestic Leader]", "Memory Stride", 57L, ChizuruCharacterMasterId, 10, null, null, null, 10046L, null]);
            AddIfMissing(183, [115L, 103L, ChizuruEpisodeId, true, "c135301", null]);
            AddIfMissing(183, [116L, 104L, ChizuruEpisodeId, false, "c135301", null]);
        }

        return changed;
    }

    public static void AppendSyntheticUserObjects(
        bool enabled,
        List<object?[]> objects,
        HashSet<long> emittedCharacterMasterIds,
        HashSet<long> emittedBaseIds,
        HashSet<long> emittedMemoryIds,
        int characterBaseObjectTag,
        DateTimeOffset nowUtc)
    {
        if (!enabled)
        {
            return;
        }

        if (emittedCharacterMasterIds.Add(ChizuruCharacterMasterId))
        {
            var chizuru = new CharacterRecord(
                Id: ChizuruCharacterMasterId,
                CharacterMasterId: ChizuruCharacterMasterId,
                CharacterBaseId: ChizuruCharacterBaseId,
                Rarity: 5,
                Level: 100,
                CharacterType: 1,
                Attribute: 4,
                AffectionLevel: 20,
                AffectionLevelPoint: 999999,
                OperatingSystemLevel: 10,
                CombatPower: 99689);
            objects.Add(SaveStore.ToTaggedCharacter(chizuru));
        }

        if (emittedBaseIds.Add(ChizuruCharacterBaseId))
        {
            objects.Add(new object?[] { characterBaseObjectTag, new object?[] { ChizuruCharacterBaseId, ChizuruCharacterBaseId, ChizuruCharacterMasterId, null } });
        }

        foreach (long memId in new[] { Strangers2MemoryId, ChizuruMemoryId })
        {
            if (emittedMemoryIds.Add(memId))
            {
                DateTimeOffset receivedAt = EpisodeAvailability.GetMemoryReceivedAt(memId, nowUtc);
                objects.Add(new object?[] { 38, new object?[] { memId, memId, receivedAt } });
            }
        }
    }

    private static bool TryToLong(object? value, out long result)
    {
        switch (value)
        {
            case long l: result = l; return true;
            case int i: result = i; return true;
            case short s: result = s; return true;
            case byte b: result = b; return true;
            case ulong ul when ul <= long.MaxValue: result = (long)ul; return true;
            case uint ui: result = ui; return true;
            default: result = 0; return false;
        }
    }
}
