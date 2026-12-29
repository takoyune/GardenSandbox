using System.Text.Json;

namespace PrivateServer.State;

/// <summary>
/// Isolated, opt-in overlay for JP-ahead collab entries stripped from EN master_data.bin.
/// All metadata lives in the embedded data file State/jp_collab_overlay.json (110 translated rows
/// covering 9 collab characters, 6 collab Memory Stories, and 12 Event Story episodes).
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

    private sealed record OverlayData(
        Dictionary<int, List<object?[]>> Tags,
        IReadOnlyList<CollabEntryInfo> Entries);

    private static readonly Lazy<OverlayData> Data = new(LoadEmbeddedOverlay);

    public static IReadOnlyList<CollabEntryInfo> Entries => Data.Value.Entries;

    public static int TotalOverlayRowCount => Data.Value.Tags.Values.Sum(v => v.Count);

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
        // Inject in dependency order so CharacterBases/Memories/Chapters exist before Episodes/Gallery
        int[] orderedTags = [41, 53, 17, 141, 37, 16, 8, 183];
        foreach (int tag in orderedTags)
        {
            if (!Data.Value.Tags.TryGetValue(tag, out List<object?[]>? rows))
            {
                continue;
            }

            foreach (object?[] row in rows)
            {
                if (row.Length == 0 || !TryToLong(row[0], out long id))
                {
                    continue;
                }

                // Skip ChapterMaster (tag 16) whose EventMaster (tag 103) is missing from EN master_data,
                // otherwise ChapterMaster.get_EventMaster() throws KeyNotFoundException on boot (e.g. 1038/1039).
                if (tag == 16 && row.Length > 4 && TryToLong(row[4], out long eventMasterId) && eventMasterId > 0 &&
                    !existing.Contains((103, eventMasterId)))
                {
                    continue;
                }

                // Only attach EpisodeMaster (tag 8) when its Mtag 13 scene rows exist in EN master_data
                // and any referenced ChapterMaster (tag 16) is present.
                if (tag == 8)
                {
                    if (!hasEpisodeScenes(id))
                    {
                        continue;
                    }

                    if (row.Length > 1 && TryToLong(row[1], out long chapterMasterId) && chapterMasterId > 0 &&
                        !existing.Contains((16, chapterMasterId)))
                    {
                        continue;
                    }
                }

                if (existing.Add((tag, id)))
                {
                    objects.Add(new object?[] { tag, CloneRow(row) });
                    changed = true;
                }
            }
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

        // Emit all 9 collab Character records + their CharacterBase links
        if (Data.Value.Tags.TryGetValue(53, out List<object?[]>? charRows))
        {
            foreach (object?[] row in charRows)
            {
                if (row.Length < 8 ||
                    !TryToLong(row[0], out long charMasterId) ||
                    !TryToLong(row[1], out long baseId))
                {
                    continue;
                }

                int attribute = TryToLong(row[7], out long attr) ? (int)attr : 1;
                int power = row.Length > 36 && TryToLong(row[36], out long cp) ? (int)cp : 90000;

                if (emittedCharacterMasterIds.Add(charMasterId))
                {
                    var ch = new CharacterRecord(
                        Id: charMasterId,
                        CharacterMasterId: charMasterId,
                        CharacterBaseId: baseId,
                        Rarity: 5,
                        Level: 100,
                        CharacterType: 1,
                        Attribute: attribute,
                        AffectionLevel: 20,
                        AffectionLevelPoint: 999999,
                        OperatingSystemLevel: 10,
                        CombatPower: power);
                    objects.Add(SaveStore.ToTaggedCharacter(ch));
                }

                if (emittedBaseIds.Add(baseId))
                {
                    objects.Add(new object?[] { characterBaseObjectTag, new object?[] { baseId, baseId, charMasterId, null } });
                }
            }
        }

        // Emit all 15 collab Memory records (tag 38)
        if (Data.Value.Tags.TryGetValue(37, out List<object?[]>? memRows))
        {
            foreach (object?[] row in memRows)
            {
                if (row.Length >= 1 && TryToLong(row[0], out long memId) && emittedMemoryIds.Add(memId))
                {
                    DateTimeOffset receivedAt = EpisodeAvailability.GetMemoryReceivedAt(memId, nowUtc);
                    objects.Add(new object?[] { 38, new object?[] { memId, memId, receivedAt } });
                }
            }
        }
    }

    private static OverlayData LoadEmbeddedOverlay()
    {
        var asm = typeof(JpCollabOverlay).Assembly;
        string? resName = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("jp_collab_overlay.json", StringComparison.OrdinalIgnoreCase));
        if (resName is null)
        {
            throw new InvalidOperationException("Embedded resource jp_collab_overlay.json not found. Available: " + string.Join(", ", asm.GetManifestResourceNames()));
        }

        using Stream? stream = asm.GetManifestResourceStream(resName);
        if (stream is null)
        {
            return new OverlayData(new Dictionary<int, List<object?[]>>(), Array.Empty<CollabEntryInfo>());
        }

        using var doc = JsonDocument.Parse(stream);
        var tags = new Dictionary<int, List<object?[]>>();
        if (doc.RootElement.TryGetProperty("tags", out JsonElement tagsElem))
        {
            foreach (JsonProperty prop in tagsElem.EnumerateObject())
            {
                if (!int.TryParse(prop.Name, out int tag))
                {
                    continue;
                }

                var list = new List<object?[]>();
                foreach (JsonElement rowElem in prop.Value.EnumerateArray())
                {
                    if (ConvertElement(rowElem) is object?[] rowArr)
                    {
                        list.Add(rowArr);
                    }
                }

                tags[tag] = list;
            }
        }

        var entries = new List<CollabEntryInfo>();
        if (doc.RootElement.TryGetProperty("entries", out JsonElement entriesElem))
        {
            foreach (JsonElement item in entriesElem.EnumerateArray())
            {
                entries.Add(new CollabEntryInfo(
                    item.GetProperty("id").GetString() ?? string.Empty,
                    item.GetProperty("kind").GetString() ?? string.Empty,
                    item.GetProperty("label").GetString() ?? string.Empty,
                    item.TryGetProperty("notes", out JsonElement n) ? (n.GetString() ?? string.Empty) : string.Empty));
            }
        }

        return new OverlayData(tags, entries);
    }

    private static object? ConvertElement(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String => el.GetString(),
        JsonValueKind.Number => el.TryGetInt64(out long l) ? (object)l : el.GetDouble(),
        JsonValueKind.Array => el.EnumerateArray().Select(ConvertElement).ToArray(),
        _ => el.GetRawText(),
    };

    private static object?[] CloneRow(object?[] row)
    {
        var copy = new object?[row.Length];
        for (int i = 0; i < row.Length; i++)
        {
            copy[i] = row[i] is object?[] nested ? CloneRow(nested) : row[i];
        }

        return copy;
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
