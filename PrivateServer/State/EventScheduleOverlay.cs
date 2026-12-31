using System.Globalization;

namespace PrivateServer.State;

public sealed record EventScheduleInfo(
    long EventId,
    long? EventGroupId,
    string Name,
    int EventType,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    DateTimeOffset? ShopEndAt);

/// <summary>
/// In-memory schedule override for time-limited Mtag 103 (EventMaster) rows.
/// Shifts an event's start/end/shop-end timestamps together so its original
/// duration and timezone offset are preserved without modifying master_data.bin.
/// </summary>
public static class EventScheduleOverlay
{
    public const long EventMasterTag = 103;

    public static IReadOnlyList<long> ExtractEventLocationIds(IReadOnlyList<object?> objects, long eventId)
    {
        long? targetGroup = null;
        var matchingEvents = new HashSet<long> { eventId };

        foreach (object? entry in objects)
        {
            if (TryGetEventRow(entry, out object?[] row, out long eid) && eid == eventId &&
                row.Length > 1 && TryToLong(row[1], out long gid))
            {
                targetGroup = gid;
                break;
            }
        }

        if (targetGroup is long tg)
        {
            foreach (object? entry in objects)
            {
                if (TryGetEventRow(entry, out object?[] row, out long eid) &&
                    row.Length > 1 && TryToLong(row[1], out long gid) && gid == tg)
                {
                    matchingEvents.Add(eid);
                }
            }
        }

        var locationIds = new List<long>();
        foreach (object? entry in objects)
        {
            // Tag 72: LocationMaster [0:LocationMasterId, 1:EventMasterId, ...]
            if (entry is object?[] tagged && tagged.Length >= 2 &&
                TryToLong(tagged[0], out long tag) && tag == 72 &&
                tagged[1] is object?[] loc && loc.Length >= 2 &&
                TryToLong(loc[0], out long locId) &&
                TryToLong(loc[1], out long locEventId) &&
                matchingEvents.Contains(locEventId))
            {
                locationIds.Add(locId);
            }
        }

        return locationIds;
    }

    public static IReadOnlyList<EventScheduleInfo> ExtractEvents(IReadOnlyList<object?> objects)
    {
        var result = new List<EventScheduleInfo>();
        foreach (object? entry in objects)
        {
            if (!TryGetEventRow(entry, out object?[] row, out long eventId))
            {
                continue;
            }

            if (!TryParseStamp(row[4], out DateTimeOffset startAt, out _, out _) ||
                !TryParseStamp(row[5], out DateTimeOffset endAt, out _, out _))
            {
                continue;
            }

            DateTimeOffset? shopEnd = row.Length > 6 && TryParseStamp(row[6], out DateTimeOffset se, out _, out _)
                ? se
                : null;
            long? groupId = row.Length > 1 && TryToLong(row[1], out long gid) ? gid : null;
            string name = row.Length > 2 ? row[2]?.ToString() ?? $"Event {eventId}" : $"Event {eventId}";
            int eventType = row.Length > 3 && TryToLong(row[3], out long et) ? (int)et : 0;

            result.Add(new EventScheduleInfo(eventId, groupId, name, eventType, startAt, endAt, shopEnd));
        }

        return result
            .OrderByDescending(e => e.StartAt)
            .ThenBy(e => e.EventId)
            .ToList();
    }

    public static bool Apply(
        IList<object?> objects,
        IReadOnlyDictionary<long, string>? reruns)
    {
        if (reruns is null || reruns.Count == 0)
        {
            return false;
        }

        bool hasStoryRerun = false;
        var deltaByGroup = new Dictionary<long, TimeSpan>();
        var bannerByEvent = new Dictionary<long, string>();
        var charReruns = new List<(string Name, DateTimeOffset OrigStart, DateTimeOffset TargetStart)>();
        long? primaryEventId = null;
        long? primaryGroupId = null;
        DateTimeOffset primaryStart = default;
        DateTimeOffset primaryEnd = default;

        foreach (object? entry in objects)
        {
            if (entry is object?[] t16 && t16.Length >= 2 &&
                TryToLong(t16[0], out long tag16) && tag16 == 16 &&
                t16[1] is object?[] ch && ch.Length > 5 &&
                TryToLong(ch[4], out long chEventId) &&
                ch[5] is string bKey && !string.IsNullOrEmpty(bKey))
            {
                bannerByEvent[chEventId] = bKey;
            }
        }

        foreach (object? entry in objects)
        {
            if (TryGetEventRow(entry, out object?[] checkRow, out long checkId) &&
                reruns.TryGetValue(checkId, out string? checkIso) &&
                DateTimeOffset.TryParse(checkIso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset targetStart) &&
                TryParseStamp(checkRow[4], out DateTimeOffset origStartCheck, out _, out _) &&
                TryParseStamp(checkRow[5], out DateTimeOffset origEndCheck, out _, out _))
            {
                TimeSpan delta = targetStart.ToUniversalTime() - origStartCheck.ToUniversalTime();
                if (TryToLong(checkRow[3], out long checkType))
                {
                    if (checkType == 4)
                    {
                        hasStoryRerun = true;
                        if (primaryEventId is null || checkId > primaryEventId.Value)
                        {
                            primaryEventId = checkId;
                            primaryGroupId = checkRow.Length > 1 && TryToLong(checkRow[1], out long pg) ? pg : null;
                            primaryStart = origStartCheck + delta;
                            primaryEnd = origEndCheck + delta;
                        }
                    }
                    else if (checkType == 7 && checkRow.Length > 2 && checkRow[2] is string charName && !string.IsNullOrWhiteSpace(charName))
                    {
                        charReruns.Add((charName.Trim(), origStartCheck.ToUniversalTime(), targetStart.ToUniversalTime()));
                    }
                }

                if (checkRow.Length > 1 && TryToLong(checkRow[1], out long gid))
                {
                    deltaByGroup[gid] = delta;
                }
            }
        }

        DateTimeOffset pastStart = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        DateTimeOffset pastEnd = new DateTimeOffset(2020, 1, 10, 0, 0, 0, TimeSpan.Zero);
        bool changed = false;

        for (int i = 0; i < objects.Count; i++)
        {
            if (TryGetEventRow(objects[i], out object?[] row, out long eventId))
            {
                if (reruns.TryGetValue(eventId, out string? startIso) &&
                    DateTimeOffset.TryParse(startIso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset newStartUtc))
                {
                    if (ShiftTriple(row, 4, 5, 6, newStartUtc))
                    {
                        changed = true;
                    }
                }
                else if (row.Length > 1 && TryToLong(row[1], out long sibGroupId) &&
                         deltaByGroup.TryGetValue(sibGroupId, out TimeSpan sibDelta))
                {
                    // Shift sibling parts (FIRST / SECOND / CHALLENGE) in the same EventGroup together.
                    if (ShiftByDelta(row, 4, 5, 6, sibDelta))
                    {
                        changed = true;
                    }
                }
                else if (hasStoryRerun && TryToLong(row[3], out long et) && et == 4)
                {
                    // Quest screen shows only one Story Event banner (highest active EventId).
                    // While a Story rerun is enabled, push other Story events into the past in memory.
                    if (ForceTriple(row, 4, 5, 6, pastStart, pastEnd))
                    {
                        changed = true;
                    }
                }

                continue;
            }

            if (objects[i] is not object?[] tagged || tagged.Length < 2 ||
                !TryToLong(tagged[0], out long tag) || tagged[1] is not object?[] inner)
            {
                continue;
            }

            // Tag 210: EventGroupMaster [0:groupId, 1:name, 2:type, 3:startAt, 4:endAt, 5:shopEndAt, ...]
            if (tag == 210 && inner.Length >= 6 && TryToLong(inner[0], out long groupId))
            {
                if (deltaByGroup.TryGetValue(groupId, out TimeSpan delta))
                {
                    if (ShiftByDelta(inner, 3, 4, 5, delta))
                    {
                        changed = true;
                    }
                }
                else if (hasStoryRerun && TryToLong(inner[2], out long gType) && gType == 1)
                {
                    if (ForceTriple(inner, 3, 4, 5, pastStart, pastEnd))
                    {
                        changed = true;
                    }
                }
            }
            // Tag 228: EventBannerMaster [0:id, 1:bannerType, 2:bannerKey, 3:startAt, 4:endAt, 5:?, 6:groupId, ...]
            else if (tag == 228 && inner.Length >= 7 && TryToLong(inner[6], out long bannerGroupId))
            {
                if (hasStoryRerun && TryToLong(inner[1], out long bType) && bType == 2 &&
                    primaryEventId is long peid && primaryGroupId is long pgid &&
                    bannerByEvent.TryGetValue(peid, out string? targetBannerKey))
                {
                    inner[2] = targetBannerKey;
                    inner[6] = pgid;
                    ForceTriple(inner, 3, 4, -1, primaryStart, primaryEnd);
                    changed = true;
                }
                else if (deltaByGroup.TryGetValue(bannerGroupId, out TimeSpan delta))
                {
                    if (ShiftByDelta(inner, 3, 4, -1, delta))
                    {
                        changed = true;
                    }
                }
                else if (hasStoryRerun && TryToLong(inner[1], out long bType2) && bType2 == 2)
                {
                    if (ForceTriple(inner, 3, 4, -1, pastStart, pastEnd))
                    {
                        changed = true;
                    }
                }
            }
        }

        // Tag 121: GachaMaster [0:id, 1:type, 2:name, 3:desc, 4:startAt, 5:endAt, ...]
        // For each rerun Character event (Type 7), activate the closest matching Pickup Recruit banner (type 2).
        if (charReruns.Count > 0)
        {
            foreach ((string charName, DateTimeOffset evStart, DateTimeOffset targetStart) in charReruns)
            {
                object?[]? bestRow = null;
                TimeSpan bestDiff = TimeSpan.MaxValue;
                DateTimeOffset bestOrigStart = default;
                DateTimeOffset bestOrigEnd = default;

                for (int i = 0; i < objects.Count; i++)
                {
                    if (objects[i] is not object?[] tagged || tagged.Length < 2 ||
                        !TryToLong(tagged[0], out long tag) || tag != 121 ||
                        tagged[1] is not object?[] gRow || gRow.Length < 6 ||
                        !TryToLong(gRow[1], out long gType) || gType != 2 ||
                        gRow[2] is not string gName ||
                        !gName.Contains(charName, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (!TryParseStamp(gRow[4], out DateTimeOffset gStart, out _, out _) ||
                        !TryParseStamp(gRow[5], out DateTimeOffset gEnd, out _, out _))
                    {
                        continue;
                    }

                    TimeSpan diff = (gStart.ToUniversalTime() - evStart).Duration();
                    if (diff < bestDiff)
                    {
                        bestDiff = diff;
                        bestRow = gRow;
                        bestOrigStart = gStart;
                        bestOrigEnd = gEnd;
                    }
                }

                if (bestRow is not null)
                {
                    TimeSpan delta = targetStart - bestOrigStart.ToUniversalTime();
                    if (ShiftByDelta(bestRow, 4, 5, -1, delta))
                    {
                        changed = true;
                    }
                }
            }
        }

        return changed;
    }

    private static bool ShiftTriple(object?[] row, int startIdx, int endIdx, int shopIdx, DateTimeOffset newStartUtc)
    {
        if (!TryParseStamp(row[startIdx], out DateTimeOffset origStart, out _, out _))
        {
            return false;
        }

        TimeSpan delta = newStartUtc.ToUniversalTime() - origStart.ToUniversalTime();
        return ShiftByDelta(row, startIdx, endIdx, shopIdx, delta);
    }

    private static bool ShiftByDelta(object?[] row, int startIdx, int endIdx, int shopIdx, TimeSpan delta)
    {
        if (!TryParseStamp(row[startIdx], out DateTimeOffset origStart, out int startOff, out bool startDt) ||
            !TryParseStamp(row[endIdx], out DateTimeOffset origEnd, out int endOff, out bool endDt))
        {
            return false;
        }

        row[startIdx] = FormatStamp(origStart + delta, startOff, startDt);
        row[endIdx] = FormatStamp(origEnd + delta, endOff, endDt);

        if (shopIdx >= 0 && row.Length > shopIdx && TryParseStamp(row[shopIdx], out DateTimeOffset origShop, out int shopOff, out bool shopDt))
        {
            row[shopIdx] = FormatStamp(origShop + delta, shopOff, shopDt);
        }

        return true;
    }

    private static bool ForceTriple(object?[] row, int startIdx, int endIdx, int shopIdx, DateTimeOffset pastStart, DateTimeOffset pastEnd)
    {
        if (!TryParseStamp(row[startIdx], out _, out int startOff, out bool startDt) ||
            !TryParseStamp(row[endIdx], out _, out int endOff, out bool endDt))
        {
            return false;
        }

        row[startIdx] = FormatStamp(pastStart, startOff, startDt);
        row[endIdx] = FormatStamp(pastEnd, endOff, endDt);

        if (shopIdx >= 0 && row.Length > shopIdx && TryParseStamp(row[shopIdx], out _, out int shopOff, out bool shopDt))
        {
            row[shopIdx] = FormatStamp(pastEnd, shopOff, shopDt);
        }

        return true;
    }

    private static bool TryGetEventRow(object? entry, out object?[] row, out long eventId)
    {
        row = Array.Empty<object?>();
        eventId = 0;

        if (entry is not object?[] tagged || tagged.Length < 2 ||
            !TryToLong(tagged[0], out long tag) || tag != EventMasterTag ||
            tagged[1] is not object?[] inner || inner.Length < 6 ||
            !TryToLong(inner[0], out eventId))
        {
            return false;
        }

        row = inner;
        return true;
    }

    private static bool TryParseStamp(
        object? value,
        out DateTimeOffset dto,
        out int offsetMinutes,
        out bool wasDateTime)
    {
        dto = default;
        offsetMinutes = 540;
        wasDateTime = false;

        if (value is not object?[] pair || pair.Length < 2)
        {
            return false;
        }

        switch (pair[0])
        {
            case DateTime dt:
                dto = new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc));
                wasDateTime = true;
                break;
            case DateTimeOffset parsedDto:
                dto = parsedDto.ToUniversalTime();
                wasDateTime = true;
                break;
            case string iso when DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset fromIso):
                dto = fromIso;
                break;
            default:
                return false;
        }

        if (TryToLong(pair[1], out long om))
        {
            offsetMinutes = (int)om;
        }

        return true;
    }

    private static object?[] FormatStamp(DateTimeOffset dto, int offsetMinutes, bool asDateTime)
    {
        DateTimeOffset utc = dto.ToUniversalTime();
        object primary = asDateTime
            ? utc.UtcDateTime
            : utc.ToString("yyyy-MM-dd'T'HH:mm:ss+00:00", CultureInfo.InvariantCulture);
        return new object?[] { primary, offsetMinutes };
    }

    private static bool TryToLong(object? value, out long result)
    {
        result = 0;
        switch (value)
        {
            case long l: result = l; return true;
            case int i: result = i; return true;
            case short s: result = s; return true;
            case byte b: result = b; return true;
            case ulong ul when ul <= long.MaxValue: result = (long)ul; return true;
            case uint ui: result = ui; return true;
            case ushort us: result = us; return true;
            case sbyte sb: result = sb; return true;
            default: return false;
        }
    }
}
