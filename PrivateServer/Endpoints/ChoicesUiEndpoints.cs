using PrivateServer.Codec;
using PrivateServer.State;

namespace PrivateServer.Endpoints;

public sealed record SetChapterRouteRequest(long RouteAChapterId, string Route);

public sealed record ChoiceOptionDto(long SelectionId, string Text);

public sealed record BranchChoiceViewDto(
    long SceneId,
    long BranchMasterId,
    long? EpisodeId,
    int EpisodeOrder,
    long? ChapterId,
    string ChapterLabel,
    string EpisodeLabel,
    string Category,
    long? SelectedSelectionId,
    bool IsExplicitlySaved,
    string? PreviewText,
    IReadOnlyList<ChoiceOptionDto> Options);

public static class ChoicesUiEndpoints
{
    private sealed record EpisodeMeta(long EpisodeId, long? ChapterId, int Order, string Label, string Title);

    private sealed class CatalogCache
    {
        public Dictionary<long, List<ChoiceOptionDto>> OptionsByBranch { get; init; } = new();
        public Dictionary<long, EpisodeMeta> EpisodesById { get; init; } = new();
        public Dictionary<long, string> ChaptersById { get; init; } = new();
        public HashSet<long> ImportantBranches { get; init; } = new();
    }

    public static IEndpointRouteBuilder MapChoicesUiEndpoints(
        this IEndpointRouteBuilder app,
        string masterDataPath,
        string? cacheRoot = null)
    {
        var catalogGate = new object();
        CatalogCache? cached = null;
        string scenesDir = string.IsNullOrWhiteSpace(cacheRoot)
            ? string.Empty
            : Path.Combine(Path.GetFullPath(cacheRoot), "episode_scenes");
        string thumbsDir = string.IsNullOrWhiteSpace(cacheRoot)
            ? string.Empty
            : Path.Combine(Path.GetFullPath(cacheRoot), "choice_thumbs");
        string eventThumbsDir = string.IsNullOrWhiteSpace(cacheRoot)
            ? string.Empty
            : Path.Combine(Path.GetFullPath(cacheRoot), "event_thumbs");

        app.MapGet("/sandbox/events/thumb/{eventId:long}.png", (long eventId) =>
        {
            if (eventId <= 0 || string.IsNullOrEmpty(eventThumbsDir))
            {
                return Results.NotFound();
            }

            string path = Path.GetFullPath(Path.Combine(eventThumbsDir, $"{eventId}.png"));
            string prefix = eventThumbsDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            {
                return Results.NotFound();
            }

            return Results.File(path, "image/png");
        });

        app.MapGet("/sandbox/choices/thumb/{episodeId:long}.png", (long episodeId) =>
        {
            if (episodeId <= 0 || string.IsNullOrEmpty(thumbsDir))
            {
                return Results.NotFound();
            }

            string path = Path.GetFullPath(Path.Combine(thumbsDir, $"{episodeId}.png"));
            string prefix = thumbsDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            {
                return Results.NotFound();
            }

            return Results.File(path, "image/png");
        });

        CatalogCache GetCatalog()
        {
            if (cached is not null)
            {
                return cached;
            }

            lock (catalogGate)
            {
                if (cached is not null)
                {
                    return cached;
                }

                cached = File.Exists(masterDataPath)
                    ? LoadCatalogFromMaster(masterDataPath)
                    : new CatalogCache();
                return cached;
            }
        }

        app.MapGet("/sandbox/choices/catalog", (string? q, string? category, SaveStore saveStore) =>
        {
            CatalogCache catalog = GetCatalog();
            IReadOnlyList<SceneBranchRecord> saved = saveStore.GetSceneBranches();
            var savedByBranch = saved.ToDictionary(b => b.BranchMasterId);

            string term = (q ?? string.Empty).Trim();
            string catFilter = (category ?? "main").Trim().ToLowerInvariant();

            var views = new List<BranchChoiceViewDto>();
            foreach ((long branchId, List<ChoiceOptionDto> opts) in catalog.OptionsByBranch.OrderBy(k => k.Key))
            {
                // Only show permanent "choice matters" branches (SceneBranchMaster.row[2] == true) with 2+ options
                if (opts.Count < 2 || !catalog.ImportantBranches.Contains(branchId))
                {
                    continue;
                }

                EpisodeMeta? ep = ResolveEpisode(branchId, catalog.EpisodesById);
                long? epId = ep?.EpisodeId;
                long? chId = ep?.ChapterId;
                string cat = ClassifyCategory(epId ?? branchId);
                if (catFilter != "all" && !string.Equals(cat, catFilter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string chapterLabel = chId is long c && catalog.ChaptersById.TryGetValue(c, out string? cl)
                    ? cl
                    : cat switch
                    {
                        "main" => "Main Story",
                        "event" => "Event Story",
                        "character" => "Character Episodes",
                        "memory" => "Memory / Special Episodes",
                        _ => "Other Stories",
                    };

                string episodeLabel = ep is not null
                    ? BuildEpisodeLabel(ep)
                    : $"Branch {branchId}";

                if (!string.IsNullOrEmpty(term))
                {
                    bool hit = branchId.ToString().Contains(term, StringComparison.OrdinalIgnoreCase)
                        || chapterLabel.Contains(term, StringComparison.OrdinalIgnoreCase)
                        || episodeLabel.Contains(term, StringComparison.OrdinalIgnoreCase)
                        || opts.Any(o => o.Text.Contains(term, StringComparison.OrdinalIgnoreCase));
                    if (!hit)
                    {
                        continue;
                    }
                }

                bool isSaved = savedByBranch.TryGetValue(branchId, out SceneBranchRecord? rec);
                long selectedId = isSaved ? rec!.SelectionId : opts[0].SelectionId;
                long sceneId = isSaved ? rec!.SceneId : (epId is long e ? e * 100L + 1L : 0L);
                string? preview = TryReadScenePreview(scenesDir, sceneId);

                views.Add(new BranchChoiceViewDto(
                    sceneId,
                    branchId,
                    epId,
                    ep?.Order ?? 0,
                    chId,
                    chapterLabel,
                    episodeLabel,
                    cat,
                    selectedId,
                    isSaved,
                    preview,
                    opts));
            }

            List<BranchChoiceViewDto> ordered = views
                .OrderBy(v => v.ChapterId ?? long.MaxValue)
                .ThenBy(v => v.EpisodeOrder)
                .ThenBy(v => v.EpisodeId ?? long.MaxValue)
                .ThenBy(v => v.BranchMasterId)
                .ToList();

            return Results.Json(ordered);
        });

        app.MapGet("/sandbox/routes", (SaveStore saveStore) => Results.Json(saveStore.GetChapterRoutePairs()));

        app.MapPost("/sandbox/routes/set", (SetChapterRouteRequest req, SaveStore saveStore) =>
        {
            if (req.RouteAChapterId <= 0)
            {
                return Results.BadRequest(new { error = "routeAChapterId must be > 0" });
            }

            string route = string.Equals(req.Route?.Trim(), "B", StringComparison.OrdinalIgnoreCase) ? "B" : "A";
            saveStore.SetChapterRoute(req.RouteAChapterId, route);
            return Results.Json(new { ok = true, req.RouteAChapterId, route });
        });

        app.MapPost("/sandbox/routes/reset", (SaveStore saveStore) =>
        {
            int cleared = saveStore.ResetChapterRoutes();
            return Results.Json(new { ok = true, cleared });
        });

        app.MapGet("/sandbox/main-quest", (SaveStore saveStore) =>
            Results.Json(MainQuestJson(saveStore.GetMainQuestProgress(), includeOk: false)));

        app.MapPost("/sandbox/main-quest/reset", (SaveStore saveStore) =>
        {
            saveStore.SetMainQuestSequences(0, 0);
            return Results.Json(MainQuestJson(saveStore.GetMainQuestProgress(), includeOk: true));
        });

        app.MapPost("/sandbox/main-quest/clear-all", (SaveStore saveStore) =>
        {
            var before = saveStore.GetMainQuestProgress();
            saveStore.SetMainQuestSequences(before.NormalMax, before.HardMax);
            return Results.Json(MainQuestJson(saveStore.GetMainQuestProgress(), includeOk: true));
        });

        app.MapPost("/sandbox/main-quest/advance", (SaveStore saveStore) =>
        {
            var before = saveStore.GetMainQuestProgress();
            int next = Math.Min(before.NormalMax, before.NormalSeq + 1);
            saveStore.SetMainQuestSequences(next, null);
            return Results.Json(MainQuestJson(saveStore.GetMainQuestProgress(), includeOk: true));
        });

        app.MapGet("/sandbox/jp-collab", (SaveStore saveStore) =>
            Results.Json(new
            {
                enabled = saveStore.IsJpCollabPreviewEnabled(),
                entries = JpCollabOverlay.Entries.Select(e => new { id = e.Id, kind = e.Kind, label = e.Label, notes = e.Notes }),
            }));

        app.MapPost("/sandbox/jp-collab/toggle", (JpCollabToggleRequest req, SaveStore saveStore) =>
        {
            bool enabled = saveStore.SetJpCollabPreviewEnabled(req.Enabled);
            return Results.Json(new { ok = true, enabled });
        });

        app.MapGet("/sandbox/qol", (SaveStore saveStore) =>
            Results.Json(new
            {
                disableMosaic = saveStore.IsDisableMosaicEnabled(),
            }));

        app.MapPost("/sandbox/qol/toggle", (QolToggleRequest req, SaveStore saveStore) =>
        {
            bool disableMosaic = saveStore.SetDisableMosaicEnabled(req.DisableMosaic);
            return Results.Json(new { ok = true, disableMosaic });
        });

        var eventsGate = new object();
        IReadOnlyList<EventScheduleInfo>? cachedEvents = null;

        IReadOnlyList<EventScheduleInfo> GetEvents()
        {
            if (cachedEvents is not null)
            {
                return cachedEvents;
            }

            lock (eventsGate)
            {
                if (cachedEvents is not null)
                {
                    return cachedEvents;
                }

                if (!File.Exists(masterDataPath))
                {
                    cachedEvents = Array.Empty<EventScheduleInfo>();
                    return cachedEvents;
                }

                byte[] raw = File.ReadAllBytes(masterDataPath);
                MasterDataPackage pkg = ApiEnvelope.DecodeMasterData(raw);
                cachedEvents = EventScheduleOverlay.ExtractEvents(pkg.Objects);
                return cachedEvents;
            }
        }

        app.MapGet("/sandbox/events", (string? q, SaveStore saveStore) =>
        {
            IReadOnlyDictionary<long, string> reruns = saveStore.GetEventReruns();
            DateTimeOffset now = DateTimeOffset.UtcNow;
            string term = (q ?? string.Empty).Trim();

            var items = GetEvents()
                .Where(e => string.IsNullOrEmpty(term)
                    || e.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || e.EventId.ToString().Contains(term, StringComparison.OrdinalIgnoreCase))
                .Select(e =>
                {
                    reruns.TryGetValue(e.EventId, out string? rerunStart);
                    double durationDays = Math.Max(0, (e.EndAt - e.StartAt).TotalDays);
                    string status = rerunStart is not null
                        ? "rerun"
                        : now < e.StartAt ? "upcoming" : (now <= e.EndAt ? "active" : "ended");
                    return new
                    {
                        eventId = e.EventId,
                        eventGroupId = e.EventGroupId,
                        name = e.Name,
                        eventType = e.EventType,
                        originalStart = e.StartAt.ToString("yyyy-MM-dd"),
                        originalEnd = e.EndAt.ToString("yyyy-MM-dd"),
                        durationDays = Math.Round(durationDays, 1),
                        rerunStart,
                        status,
                    };
                })
                .ToList();

            return Results.Json(new { events = items });
        });

        app.MapPost("/sandbox/events/rerun", (EventRerunRequest req, SaveStore saveStore) =>
        {
            if (req.EventId <= 0)
            {
                return Results.BadRequest(new { error = "eventId must be > 0" });
            }

            DateTimeOffset? startUtc = req.Enabled ? new DateTimeOffset(DateTimeOffset.UtcNow.Date, TimeSpan.Zero) : null;
            string? rerunStart = saveStore.SetEventRerun(req.EventId, startUtc);
            return Results.Json(new { ok = true, eventId = req.EventId, rerunStart });
        });

        app.MapPost("/sandbox/events/reset", (SaveStore saveStore) =>
        {
            saveStore.ClearEventReruns();
            return Results.Json(new { ok = true });
        });

        app.MapPost("/sandbox/events/reset-progress", (EventProgressResetRequest req, SaveStore saveStore) =>
        {
            if (req.EventId <= 0)
            {
                return Results.BadRequest(new { error = "eventId must be > 0" });
            }

            if (!File.Exists(masterDataPath))
            {
                return Results.NotFound(new { error = "master_data.bin not found" });
            }

            MasterDataPackage pkg = ApiEnvelope.DecodeMasterDataFile(masterDataPath);
            IReadOnlyList<long> locIds = EventScheduleOverlay.ExtractEventLocationIds(pkg.Objects, req.EventId);
            int resetCount = saveStore.ResetLocationSequences(locIds);
            return Results.Json(new { ok = true, eventId = req.EventId, locations = locIds, resetCount });
        });

        app.MapGet("/sandbox/choices-ui", () => Results.Content(ChoicesUiHtml, "text/html; charset=utf-8"));

        return app;
    }

    public sealed record JpCollabToggleRequest(bool Enabled);
    public sealed record QolToggleRequest(bool DisableMosaic);
    public sealed record EventRerunRequest(long EventId, bool Enabled);
    public sealed record EventProgressResetRequest(long EventId);

    public static Dictionary<long, List<ChoiceOptionDto>> ExtractBranchOptions(IReadOnlyList<object?> objects) =>
        BuildCatalog(objects).OptionsByBranch;

    private static CatalogCache LoadCatalogFromMaster(string masterDataPath)
    {
        MasterDataPackage pkg = ApiEnvelope.DecodeMasterDataFile(masterDataPath);
        return BuildCatalog(pkg.Objects);
    }

    private static CatalogCache BuildCatalog(IReadOnlyList<object?> objects)
    {
        var optionsByBranch = new Dictionary<long, List<ChoiceOptionDto>>();
        var episodesById = new Dictionary<long, EpisodeMeta>();
        var chaptersById = new Dictionary<long, string>();
        var importantBranches = new HashSet<long>();

        foreach (object? entry in objects)
        {
            if (entry is not object?[] tagged || tagged.Length < 2 ||
                !TryToLong(tagged[0], out long tag) ||
                tagged[1] is not object?[] row)
            {
                continue;
            }

            if (tag == 12 && row.Length >= 3 &&
                TryToLong(row[0], out long selId) &&
                TryToLong(row[1], out long branchId))
            {
                string text = Convert.ToString(row[2]) ?? $"Option {selId}";
                if (!optionsByBranch.TryGetValue(branchId, out List<ChoiceOptionDto>? list))
                {
                    list = new List<ChoiceOptionDto>();
                    optionsByBranch[branchId] = list;
                }

                list.Add(new ChoiceOptionDto(selId, text));
            }
            else if (tag == 10 && row.Length >= 3 &&
                     TryToLong(row[0], out long bmId) &&
                     row[2] is bool isImportant && isImportant)
            {
                importantBranches.Add(bmId);
            }
            else if (tag == 8 && row.Length >= 4 && TryToLong(row[0], out long epId))
            {
                long? chId = row[1] is not null && TryToLong(row[1], out long c) ? c : null;
                string label = Convert.ToString(row[2]) ?? string.Empty;
                string title = Convert.ToString(row[3]) ?? string.Empty;
                int order = row.Length >= 5 && TryToLong(row[4], out long o) ? (int)o : 0;
                episodesById[epId] = new EpisodeMeta(epId, chId, order, label, title);
            }
            else if (tag == 16 && row.Length >= 3 && TryToLong(row[0], out long chapId))
            {
                string part = Convert.ToString(row[1]) ?? string.Empty;
                string name = Convert.ToString(row[2]) ?? string.Empty;
                string combined = string.IsNullOrWhiteSpace(part)
                    ? name
                    : (string.IsNullOrWhiteSpace(name) || string.Equals(part, name, StringComparison.OrdinalIgnoreCase)
                        ? part
                        : $"{part} — {name}");
                chaptersById[chapId] = string.IsNullOrWhiteSpace(combined) ? $"Chapter {chapId}" : combined;
            }
        }

        foreach (List<ChoiceOptionDto> list in optionsByBranch.Values)
        {
            list.Sort((a, b) => a.SelectionId.CompareTo(b.SelectionId));
        }

        return new CatalogCache
        {
            OptionsByBranch = optionsByBranch,
            EpisodesById = episodesById,
            ChaptersById = chaptersById,
            ImportantBranches = importantBranches,
        };
    }

    private static EpisodeMeta? ResolveEpisode(long branchId, Dictionary<long, EpisodeMeta> episodesById)
    {
        if (episodesById.TryGetValue(branchId, out EpisodeMeta? direct))
        {
            return direct;
        }

        if (branchId >= 1_000_000 && episodesById.TryGetValue(branchId / 10, out EpisodeMeta? parent))
        {
            return parent;
        }

        return null;
    }

    private static string BuildEpisodeLabel(EpisodeMeta ep)
    {
        if (string.IsNullOrWhiteSpace(ep.Label))
        {
            return string.IsNullOrWhiteSpace(ep.Title) ? $"Episode {ep.EpisodeId}" : ep.Title;
        }

        return string.IsNullOrWhiteSpace(ep.Title) ? ep.Label : $"{ep.Label} — {ep.Title}";
    }

    private static string ClassifyCategory(long id)
    {
        string s = id.ToString();
        if (s.StartsWith("10", StringComparison.Ordinal))
        {
            return "main";
        }

        if (s.StartsWith("20", StringComparison.Ordinal) || s.StartsWith("30", StringComparison.Ordinal))
        {
            return "event";
        }

        if (s.StartsWith("61", StringComparison.Ordinal))
        {
            return "character";
        }

        if (s.StartsWith("40", StringComparison.Ordinal) || s.StartsWith("50", StringComparison.Ordinal))
        {
            return "memory";
        }

        return "other";
    }

    private static object MainQuestJson((int NormalSeq, int NormalMax, int HardSeq, int HardMax) p, bool includeOk) =>
        includeOk
            ? new { ok = true, normalSeq = p.NormalSeq, normalMax = p.NormalMax, hardSeq = p.HardSeq, hardMax = p.HardMax }
            : new { normalSeq = p.NormalSeq, normalMax = p.NormalMax, hardSeq = p.HardSeq, hardMax = p.HardMax };

    private static string? TryReadScenePreview(string scenesDir, long sceneId)
    {
        if (string.IsNullOrEmpty(scenesDir) || sceneId <= 0)
        {
            return null;
        }

        string path = Path.Combine(scenesDir, $"{sceneId}.bin");
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            byte[] raw = File.ReadAllBytes(path);
            if (raw.Length >= 2 && raw[0] == 0x1F && raw[1] == 0x8B &&
                !IoHelpers.TryDecompressGzip(raw, BestHttpCacheSync.MaxSceneBinBytes, out raw))
            {
                return null;
            }

            object?[] frames = MessagePack.MessagePackSerializer.Deserialize<object?[]>(
                raw,
                ApiEnvelope.CompressedOptions) ?? Array.Empty<object?>();
            foreach (object? f in frames.Take(8))
            {
                if (f is object?[] arr && arr.Length > 4 && arr[4] is string json && !string.IsNullOrWhiteSpace(json))
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("Phrase", out var phrase) &&
                        phrase.TryGetProperty("Text", out var textProp))
                    {
                        string? text = textProp.GetString()?.Replace('\n', ' ').Trim();
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            return text.Length > 95 ? text[..95] + "…" : text;
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or MessagePack.MessagePackSerializationException or System.Text.Json.JsonException)
        {
            return null;
        }

        return null;
    }

    private static bool TryToLong(object? val, out long result)
    {
        switch (val)
        {
            case long l: result = l; return true;
            case ulong ul when ul <= long.MaxValue: result = (long)ul; return true;
            case int i: result = i; return true;
            case uint ui: result = ui; return true;
            case short s: result = s; return true;
            case ushort us: result = us; return true;
            case byte b: result = b; return true;
            case sbyte sb: result = sb; return true;
            default: result = 0; return false;
        }
    }

    private const string ChoicesUiHtml = """
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width, initial-scale=1" />
<title>GardenSandbox — Story Controls</title>
<style>
  :root {
    --bg: #111214;
    --surface: #181a1f;
    --surface-2: #20232a;
    --line: rgba(255, 255, 255, 0.08);
    --line-strong: rgba(255, 255, 255, 0.14);
    --text: #eceef2;
    --muted: #8b92a1;
    --faint: #636978;
    --accent: #e86f9a;
    --accent-soft: rgba(232, 111, 154, 0.14);
    --accent-line: rgba(232, 111, 154, 0.42);
    --mono: ui-monospace, "Cascadia Code", "SFMono-Regular", Consolas, monospace;
  }
  * { box-sizing: border-box; }
  body {
    font-family: "Segoe UI", system-ui, -apple-system, sans-serif;
    background: var(--bg);
    color: var(--text);
    margin: 0;
    padding: 32px 20px 64px;
    line-height: 1.45;
    -webkit-font-smoothing: antialiased;
  }
  .wrap { max-width: 960px; margin: 0 auto; }

  /* Header */
  header {
    display: flex;
    align-items: flex-end;
    justify-content: space-between;
    gap: 20px;
    flex-wrap: wrap;
    padding-bottom: 20px;
    border-bottom: 1px solid var(--line);
    margin-bottom: 24px;
  }
  .brand { font-family: var(--mono); font-size: 12px; color: var(--faint); margin-bottom: 4px; }
  h1 { margin: 0; font-size: 24px; font-weight: 650; letter-spacing: -0.02em; color: #f6f7f9; }
  .hint { margin: 6px 0 0; font-size: 13px; color: var(--muted); }

  /* Segmented View Switch */
  .view-switch {
    display: inline-flex;
    padding: 4px;
    border-radius: 10px;
    background: var(--surface);
    border: 1px solid var(--line);
    gap: 4px;
  }
  .view-btn {
    appearance: none;
    border: 1px solid transparent;
    background: transparent;
    color: var(--muted);
    font: inherit;
    font-size: 13px;
    font-weight: 500;
    padding: 7px 14px;
    border-radius: 7px;
    cursor: pointer;
    display: inline-flex;
    align-items: center;
    gap: 8px;
    transition: background 120ms ease, color 120ms ease, border-color 120ms ease;
  }
  .view-btn:hover { color: var(--text); }
  .view-btn.active {
    background: var(--surface-2);
    color: var(--text);
    border-color: var(--line-strong);
  }
  .view-btn .n {
    font-family: var(--mono);
    font-size: 11px;
    color: var(--faint);
  }
  .view-btn.active .n { color: var(--accent); }
  .view-btn:focus-visible, button:focus-visible, input:focus-visible {
    outline: 2px solid var(--accent);
    outline-offset: 2px;
  }

  /* Toolbar */
  .toolbar {
    display: flex;
    align-items: center;
    gap: 10px;
    margin-bottom: 18px;
    flex-wrap: wrap;
  }
  .toolbar .summary {
    font-size: 13px;
    color: var(--muted);
    margin-right: auto;
  }
  input[type=text] {
    flex: 1;
    min-width: 240px;
    padding: 9px 12px;
    border-radius: 8px;
    border: 1px solid var(--line);
    background: var(--surface);
    color: var(--text);
    font-size: 13px;
  }
  input[type=text]::placeholder { color: var(--faint); }
  .btn {
    appearance: none;
    padding: 8px 13px;
    border-radius: 8px;
    border: 1px solid var(--line);
    background: var(--surface);
    color: var(--text);
    cursor: pointer;
    font: inherit;
    font-size: 13px;
    font-weight: 500;
    transition: background 120ms ease, border-color 120ms ease;
  }
  .btn:hover { background: var(--surface-2); border-color: var(--line-strong); }
  .btn-quiet {
    background: transparent;
    color: var(--muted);
    border-color: transparent;
  }
  .btn-quiet:hover { color: var(--text); background: var(--surface); border-color: var(--line); }

  /* Routes Grid */
  .routes-grid {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 12px;
  }
  @media (max-width: 720px) {
    .routes-grid { grid-template-columns: 1fr; }
  }
  .route-card {
    background: var(--surface);
    border: 1px solid var(--line);
    border-radius: 14px;
    padding: 14px;
    display: flex;
    flex-direction: column;
    gap: 12px;
  }
  .route-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 10px;
  }
  .route-ch {
    font-size: 14px;
    font-weight: 600;
    color: var(--text);
  }
  .route-state {
    font-family: var(--mono);
    font-size: 11px;
    color: var(--faint);
  }
  .route-state.is-b { color: var(--accent); }
  .route-options {
    display: grid;
    grid-template-columns: 1fr 1fr;
    gap: 8px;
  }
  .route-opt {
    appearance: none;
    text-align: left;
    padding: 10px 11px;
    border-radius: 9px;
    border: 1px solid var(--line);
    background: var(--bg);
    color: var(--muted);
    cursor: pointer;
    font: inherit;
    transition: border-color 120ms ease, background 120ms ease, color 120ms ease;
  }
  .route-opt:hover { border-color: var(--line-strong); color: var(--text); }
  .route-opt.selected {
    background: var(--accent-soft);
    border-color: var(--accent-line);
    color: var(--text);
  }
  .route-opt .key {
    font-family: var(--mono);
    font-size: 10px;
    color: var(--faint);
    display: block;
    margin-bottom: 3px;
  }
  .route-opt.selected .key { color: var(--accent); }
  .route-opt .name {
    font-size: 13px;
    font-weight: 600;
    display: block;
    line-height: 1.3;
  }
  .route-opt .ep-title {
    font-size: 11px;
    color: var(--muted);
    display: block;
    margin-top: 2px;
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  /* Dialogue Choices */
  .chapter { margin-bottom: 24px; }
  .chapter-title {
    font-size: 13px;
    font-weight: 600;
    color: var(--muted);
    margin: 0 0 10px;
    padding-bottom: 6px;
    border-bottom: 1px solid var(--line);
  }
  /* Nested sub-items (Dialogue Choices under a Chapter Route) */
  .sub-choices {
    margin: 2px 0 0 18px;
    padding-left: 16px;
    border-left: 2px solid var(--line);
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
  .sub-label {
    font-family: var(--mono);
    font-size: 11px;
    color: var(--faint);
    margin: 4px 0 2px;
  }
  .card {
    background: var(--surface);
    border: 1px solid var(--line);
    border-radius: 12px;
    padding: 10px 12px;
    display: flex;
    gap: 12px;
    align-items: flex-start;
  }
  .thumb {
    width: 160px;
    height: 90px;
    object-fit: cover;
    border-radius: 9px;
    background: var(--bg);
    flex-shrink: 0;
  }
  @media (max-width: 600px) {
    .card { flex-direction: column; }
    .thumb { width: 100%; height: 150px; }
  }
  .card-body { flex: 1; min-width: 0; }
  .meta {
    display: flex;
    justify-content: space-between;
    align-items: center;
    gap: 8px;
    margin-bottom: 4px;
  }
  .ep-label { font-size: 14px; font-weight: 600; color: var(--text); }
  .status {
    font-family: var(--mono);
    font-size: 11px;
    color: var(--faint);
    margin-left: 8px;
    font-weight: 400;
  }
  .status.saved { color: var(--accent); }
  .preview {
    font-size: 12px;
    color: var(--muted);
    margin: 0 0 10px;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
  .opts { display: flex; flex-wrap: wrap; gap: 8px; }
  .opt {
    appearance: none;
    padding: 7px 12px;
    border-radius: 8px;
    border: 1px solid var(--line);
    background: var(--bg);
    color: var(--muted);
    cursor: pointer;
    font: inherit;
    font-size: 13px;
    transition: border-color 120ms ease, background 120ms ease, color 120ms ease;
  }
  .opt:hover { border-color: var(--line-strong); color: var(--text); }
  .opt.selected {
    background: var(--accent-soft);
    border-color: var(--accent-line);
    color: var(--text);
    font-weight: 500;
  }

  .panel { display: none; }
  .panel.active { display: block; }
  .tabs { display: flex; gap: 6px; margin-bottom: 18px; border-bottom: 1px solid var(--line); padding-bottom: 10px; }
  .tab {
    appearance: none;
    padding: 7px 14px;
    border-radius: 8px;
    border: 1px solid transparent;
    background: transparent;
    color: var(--muted);
    cursor: pointer;
    font: inherit;
    font-size: 13px;
    font-weight: 500;
  }
  .tab:hover { color: var(--text); }
  .tab.active {
    background: var(--surface);
    border-color: var(--line);
    color: var(--text);
  }
  .mq-card {
    background: var(--surface);
    border: 1px solid var(--line);
    border-radius: 14px;
    padding: 20px;
    margin-bottom: 14px;
  }
  .mq-row {
    display: flex;
    justify-content: space-between;
    align-items: center;
    padding: 10px 0;
    border-bottom: 1px solid var(--line);
    font-size: 13px;
  }
  .mq-row:last-of-type { border-bottom: none; }
  .mq-val { color: var(--text); font-variant-numeric: tabular-nums; }
  .mq-actions { display: flex; flex-wrap: wrap; gap: 10px; margin-top: 16px; }
  .empty {
    color: var(--muted);
    font-size: 13px;
    padding: 28px;
    text-align: center;
    background: var(--surface);
    border-radius: 14px;
    border: 1px solid var(--line);
  }
  .toast {
    position: fixed;
    bottom: 20px;
    right: 20px;
    background: var(--surface-2);
    border: 1px solid var(--accent-line);
    color: var(--text);
    padding: 9px 14px;
    border-radius: 9px;
    font-size: 13px;
    display: none;
  }
</style>
</head>
<body>
<div class="wrap">
  <header>
    <div>
      <div class="brand">GardenSandbox · 127.0.0.1:5055</div>
      <h1>Story Choices</h1>
      <p class="hint">Pick Route A/B and story choices for each chapter. Changes save immediately — restart the game to apply.</p>
    </div>
  </header>

  <div class="tabs">
    <button id="tab-choices" class="tab active" onclick="switchTab('choices')">Story Choices</button>
    <button id="tab-mq" class="tab" onclick="switchTab('mq')">Main Quest</button>
    <button id="tab-jp" class="tab" onclick="switchTab('jp')">JP Preview</button>
    <button id="tab-qol" class="tab" onclick="switchTab('qol')">QoL</button>
    <button id="tab-events" class="tab" onclick="switchTab('events')">Events</button>
  </div>

  <div id="panel-choices" class="panel active">
    <div class="toolbar">
      <input id="q" type="text" placeholder="Filter by chapter, character, or choice text..." />
      <button class="btn" onclick="loadAll()">Search</button>
      <button class="btn btn-quiet" onclick="resetAll()">Reset all</button>
    </div>
    <div id="count" class="hint" style="margin: -8px 0 18px;"></div>
    <div id="list"></div>
  </div>

  <div id="panel-jp" class="panel">
    <div class="mq-card">
      <div style="font-size:15px;font-weight:500;margin-bottom:4px;">JP Collab Preview (Isolated Overlay)</div>
      <div class="hint" style="margin-bottom:14px;">Off by default. Restores stripped JP-ahead collab characters and memories in memory only — skips any ID that official EN <code>master_data.bin</code> already includes. Restart the game after toggling.</div>
      <div class="mq-row">
        <span>Status: <strong id="jp-status">Loading...</strong></span>
        <button id="jp-toggle-btn" class="btn" onclick="toggleJpCollab()">Toggle</button>
      </div>
      <div id="jp-entries" style="margin-top:14px;display:flex;flex-direction:column;gap:8px;"></div>
    </div>
  </div>

  <div id="panel-qol" class="panel">
    <div class="mq-card">
      <div style="font-size:15px;font-weight:500;margin-bottom:4px;">Disable Dynamic Mosaic</div>
      <div class="hint" style="margin-bottom:14px;">Off by default. Skips the real-time Unity mosaic shader pass (<code>MosaicRendererFeature</code>) on <code>--private-server</code> only. Cannot remove pixels baked into textures. Restart the game after toggling.</div>
      <div class="mq-row">
        <span>Status: <strong id="mosaic-status">Loading...</strong></span>
        <button id="mosaic-toggle-btn" class="btn" onclick="toggleDisableMosaic()">Toggle</button>
      </div>
    </div>
  </div>

  <div id="panel-events" class="panel">
    <div class="mq-card">
      <div style="font-size:15px;font-weight:500;margin-bottom:4px;">Event Re-run (In-Memory Schedule)</div>
      <div class="hint" style="margin-bottom:14px;">Shifts any time-limited event's start date to today in memory while keeping its original length. Never modifies <code>master_data.bin</code> on disk. Restart the game to apply.</div>
      <div id="ev-cats" style="display:flex;flex-wrap:wrap;gap:6px;margin-bottom:12px;">
        <button class="btn ev-cat active" data-cat="story" onclick="setEventCat('story')">Story</button>
        <button class="btn btn-quiet ev-cat" data-cat="raid" onclick="setEventCat('raid')">Boss / Raid</button>
        <button class="btn btn-quiet ev-cat" data-cat="maze" onclick="setEventCat('maze')">Maze</button>
        <button class="btn btn-quiet ev-cat" data-cat="comp" onclick="setEventCat('comp')">Group / Comp</button>
        <button class="btn btn-quiet ev-cat" data-cat="char" onclick="setEventCat('char')">Characters</button>
        <button class="btn btn-quiet ev-cat" data-cat="other" onclick="setEventCat('other')">Other</button>
        <button class="btn btn-quiet ev-cat" data-cat="all" onclick="setEventCat('all')">All</button>
      </div>
      <div class="toolbar" style="margin-bottom:12px;">
        <input id="ev-q" type="text" placeholder="Filter by event name or ID..." oninput="renderEvents()" />
        <button class="btn btn-quiet" onclick="resetAllEvents()">Reset all</button>
      </div>
      <div id="ev-count" class="hint" style="margin-bottom:10px;"></div>
      <div id="ev-list" style="display:flex;flex-direction:column;gap:8px;"></div>
    </div>
  </div>

  <div id="panel-mq" class="panel">
    <div class="mq-card">
      <div style="font-size:15px;font-weight:500;margin-bottom:4px;">Main Quest Progress</div>
      <div class="hint" style="margin-bottom:14px;">Changes save to <code>private_save.json</code> immediately — restart the game to apply. Characters, memories, and episodes stay unlocked.</div>
      <div class="mq-row">
        <span>Main Quest (Normal)</span>
        <span id="mq-normal" class="mq-val">—</span>
      </div>
      <div class="mq-row">
        <span>Main Quest (Hard)</span>
        <span id="mq-hard" class="mq-val">—</span>
      </div>
      <div class="mq-actions">
        <button class="btn" onclick="clearAllMainQuest()">Clear all Main Quest battles</button>
        <button class="btn btn-quiet" onclick="skipNextMainQuest()">Clear next stage (+1)</button>
        <button class="btn btn-quiet" onclick="resetMainQuest()">Reset all Main Quest</button>
      </div>
    </div>
  </div>
</div>
<div id="toast" class="toast"></div>
<script>
const listEl = document.getElementById('list');
const countEl = document.getElementById('count');
const qEl = document.getElementById('q');
const toastEl = document.getElementById('toast');
let toastTimer = null;

function toast(msg) {
  toastEl.textContent = msg;
  toastEl.style.display = 'block';
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => toastEl.style.display = 'none', 2200);
}

function shortRouteName(raw) {
  return String(raw || '').replace(/\s+Route$/i, '').trim() || raw;
}

function chapterGroupKeyFromRoute(routeAChapterId) {
  // 100103 -> 1001 (Ch. 1), 101203 -> 1012 (Part 2 Ch. 1)
  return Math.floor(Number(routeAChapterId) / 100);
}

function chapterGroupKeyFromChoice(item) {
  if (item.chapterId != null) return Math.floor(Number(item.chapterId) / 100);
  if (item.episodeId != null) return Math.floor(Number(item.episodeId) / 1000);
  return 999999;
}

function chapterGroupTitle(groupKey, routePair, choices) {
  if (routePair) {
    const m = String(routePair.chapterLabel || '').match(/^(Ch\.\s*\d+)/i);
    if (m) return groupKey >= 1012 ? `Part 2 — ${m[1]}` : m[1];
  }
  const first = choices[0];
  if (first && first.chapterLabel) {
    const parts = String(first.chapterLabel).split('—')[0].trim();
    return parts.replace(/-\d+$/, '');
  }
  return `Chapter ${groupKey}`;
}

async function loadAll() {
  const q = qEl.value.trim().toLowerCase();
  let routes, choices;
  try {
    const [routesRes, choicesRes] = await Promise.all([
      fetch('/sandbox/routes'),
      fetch('/sandbox/choices/catalog?category=main'),
    ]);
    if (!routesRes.ok || !choicesRes.ok) {
      throw new Error(`HTTP ${!routesRes.ok ? routesRes.status : choicesRes.status}`);
    }
    [routes, choices] = await Promise.all([routesRes.json(), choicesRes.json()]);
  } catch (err) {
    countEl.textContent = `Failed to load choices (${err.message})`;
    return;
  }

  const groups = new Map();
  const ensure = (key) => {
    if (!groups.has(key)) groups.set(key, { key, route: null, choices: [] });
    return groups.get(key);
  };

  for (const r of routes) {
    if (q) {
      const hay = `${r.chapterLabel} ${r.routeARouteName} ${r.routeATitle} ${r.routeBRouteName} ${r.routeBTitle}`.toLowerCase();
      if (!hay.includes(q)) continue;
    }
    ensure(chapterGroupKeyFromRoute(r.routeAChapterId)).route = r;
  }

  for (const c of choices) {
    if (q) {
      const hay = `${c.chapterLabel} ${c.episodeLabel} ${(c.options || []).map(o => o.text).join(' ')}`.toLowerCase();
      if (!hay.includes(q)) continue;
    }
    ensure(chapterGroupKeyFromChoice(c)).choices.push(c);
  }

  const ordered = Array.from(groups.values()).sort((a, b) => a.key - b.key);
  const routeCount = ordered.filter(g => g.route).length;
  const choiceCount = ordered.reduce((sum, g) => sum + g.choices.length, 0);
  countEl.textContent = `${routeCount} chapter route(s) · ${choiceCount} dialogue choice(s)`;

  listEl.replaceChildren();
  if (!ordered.length) {
    const empty = document.createElement('div');
    empty.className = 'empty';
    empty.textContent = 'No chapters or choices match that filter.';
    listEl.appendChild(empty);
    return;
  }

  for (const g of ordered) {
    const sec = document.createElement('div');
    sec.className = 'chapter';

    const title = document.createElement('div');
    title.className = 'chapter-title';
    title.textContent = chapterGroupTitle(g.key, g.route, g.choices);
    sec.appendChild(title);

    if (g.route) {
      const p = g.route;
      const card = document.createElement('div');
      card.className = 'route-card';
      card.style.marginBottom = '10px';

      const head = document.createElement('div');
      head.className = 'route-head';
      const ch = document.createElement('span');
      ch.className = 'route-ch';
      ch.textContent = `${p.chapterLabel} — Route Split`;
      const state = document.createElement('span');
      state.className = 'route-state' + (p.selectedRoute === 'B' ? ' is-b' : '');
      state.textContent = p.selectedRoute === 'B' ? 'Route B active' : 'Route A active';
      head.appendChild(ch);
      head.appendChild(state);
      card.appendChild(head);

      const opts = document.createElement('div');
      opts.className = 'route-options';
      const mkOpt = (key, name, epTitle, selected) => {
        const btn = document.createElement('button');
        btn.className = 'route-opt' + (selected ? ' selected' : '');
        const k = document.createElement('span');
        k.className = 'key';
        k.textContent = `ROUTE ${key}`;
        const n = document.createElement('span');
        n.className = 'name';
        n.textContent = shortRouteName(name);
        const t = document.createElement('span');
        t.className = 'ep-title';
        t.textContent = epTitle || '';
        btn.appendChild(k);
        btn.appendChild(n);
        btn.appendChild(t);
        btn.onclick = () => setRoute(p.routeAChapterId, key, p.chapterLabel, shortRouteName(name));
        return btn;
      };
      opts.appendChild(mkOpt('A', p.routeARouteName, p.routeATitle, p.selectedRoute === 'A'));
      opts.appendChild(mkOpt('B', p.routeBRouteName, p.routeBTitle, p.selectedRoute === 'B'));
      card.appendChild(opts);
      sec.appendChild(card);
    }

    const subWrap = g.route && g.choices.length ? document.createElement('div') : sec;
    if (g.route && g.choices.length) {
      subWrap.className = 'sub-choices';
      const subLabel = document.createElement('div');
      subLabel.className = 'sub-label';
      subLabel.textContent = `Dialogue choices (${g.choices.length})`;
      subWrap.appendChild(subLabel);
    }

    for (const item of g.choices) {
      const card = document.createElement('div');
      card.className = 'card';

      const body = document.createElement('div');
      body.className = 'card-body';

      const meta = document.createElement('div');
      meta.className = 'meta';
      const left = document.createElement('span');
      left.className = 'ep-label';
      left.textContent = item.episodeLabel;
      const status = document.createElement('span');
      status.className = 'status' + (item.isExplicitlySaved ? ' saved' : '');
      status.textContent = item.isExplicitlySaved ? 'Custom' : 'Default';
      left.appendChild(status);
      meta.appendChild(left);

      if (item.isExplicitlySaved) {
        const resetBtn = document.createElement('button');
        resetBtn.className = 'btn btn-quiet';
        resetBtn.textContent = 'Reset';
        resetBtn.onclick = () => resetBranch(item.branchMasterId);
        meta.appendChild(resetBtn);
      }
      body.appendChild(meta);

      if (item.previewText) {
        const prev = document.createElement('p');
        prev.className = 'preview';
        prev.textContent = item.previewText;
        body.appendChild(prev);
      }

      const opts = document.createElement('div');
      opts.className = 'opts';
      for (const o of item.options) {
        const btn = document.createElement('button');
        btn.className = 'opt' + (o.selectionId === item.selectedSelectionId ? ' selected' : '');
        btn.textContent = o.text;
        btn.title = `Branch ${item.branchMasterId} · Selection ${o.selectionId}`;
        btn.onclick = () => setChoice(item.sceneId || 0, item.branchMasterId, o.selectionId, o.text);
        opts.appendChild(btn);
      }

      body.appendChild(opts);
      card.appendChild(body);
      subWrap.appendChild(card);
    }

    if (g.route && g.choices.length) {
      sec.appendChild(subWrap);
    }

    listEl.appendChild(sec);
  }
}

async function apiPost(url, payload) {
  const res = await fetch(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(payload),
  });
  if (!res.ok) throw new Error(`HTTP ${res.status}`);
  return res;
}

async function setRoute(routeAChapterId, route, label, name) {
  try {
    await apiPost('/sandbox/routes/set', { routeAChapterId, route });
    toast(`${label} -> Route ${route} (${name})`);
    await loadAll();
  } catch (err) {
    toast(`Failed to save route: ${err.message}`);
  }
}

async function setChoice(sceneId, branchMasterId, selectionId, text) {
  try {
    await apiPost('/sandbox/choices/set', { sceneId, branchMasterId, selectionId });
    toast(`Saved: ${text}`);
    await loadAll();
  } catch (err) {
    toast(`Failed to save choice: ${err.message}`);
  }
}

async function resetBranch(branchMasterId) {
  try {
    await apiPost('/sandbox/choices/reset', { branchMasterId });
    toast(`Reset branch ${branchMasterId}`);
    await loadAll();
  } catch (err) {
    toast(`Failed to reset branch: ${err.message}`);
  }
}

async function resetAll() {
  if (!confirm('Reset all routes to Route A and all dialogue choices to default?')) return;
  try {
    await Promise.all([
      apiPost('/sandbox/routes/reset', {}),
      apiPost('/sandbox/choices/reset', {}),
    ]);
    toast('All routes and choices reset');
    await loadAll();
  } catch (err) {
    toast(`Failed to reset all: ${err.message}`);
  }
}

function switchTab(name) {
  document.getElementById('tab-choices').classList.toggle('active', name === 'choices');
  document.getElementById('tab-mq').classList.toggle('active', name === 'mq');
  document.getElementById('tab-jp').classList.toggle('active', name === 'jp');
  document.getElementById('tab-qol').classList.toggle('active', name === 'qol');
  document.getElementById('tab-events').classList.toggle('active', name === 'events');
  document.getElementById('panel-choices').classList.toggle('active', name === 'choices');
  document.getElementById('panel-mq').classList.toggle('active', name === 'mq');
  document.getElementById('panel-jp').classList.toggle('active', name === 'jp');
  document.getElementById('panel-qol').classList.toggle('active', name === 'qol');
  document.getElementById('panel-events').classList.toggle('active', name === 'events');
  if (name === 'mq') loadMainQuest();
  if (name === 'jp') loadJpCollab();
  if (name === 'qol') loadQolSettings();
  if (name === 'events') loadEvents();
}

let allEventsCache = [];
let eventCat = 'story';

function classifyEventType(t) {
  if (t === 4) return { key: 'story', label: 'Story' };
  if (t === 7) return { key: 'char', label: 'Character' };
  if (t === 9) return { key: 'raid', label: 'Boss / Raid' };
  if (t === 11) return { key: 'maze', label: 'Maze' };
  if (t === 5 || t === 8 || t === 12) return { key: 'comp', label: 'Group / Comp' };
  return { key: 'other', label: 'Other' };
}

function setEventCat(cat) {
  eventCat = cat;
  for (const b of document.querySelectorAll('.ev-cat')) {
    const active = b.dataset.cat === cat;
    b.classList.toggle('active', active);
    b.classList.toggle('btn-quiet', !active);
  }
  renderEvents();
}

async function loadEvents() {
  try {
    const res = await fetch('/sandbox/events');
    if (!res.ok) throw new Error(`HTTP ${res.status}`);
    const d = await res.json();
    allEventsCache = d.events || [];
    renderEvents();
  } catch (err) {
    document.getElementById('ev-count').textContent = `Error: ${err.message}`;
  }
}

function renderEvents() {
  const q = (document.getElementById('ev-q')?.value || '').trim().toLowerCase();
  const filtered = allEventsCache
    .filter(ev => {
      const cat = classifyEventType(ev.eventType);
      if (eventCat !== 'all' && cat.key !== eventCat) return false;
      if (!q) return true;
      return ev.name.toLowerCase().includes(q) || String(ev.eventId).includes(q);
    })
    .sort((a, b) => {
      if (a.status === 'rerun' && b.status !== 'rerun') return -1;
      if (b.status === 'rerun' && a.status !== 'rerun') return 1;
      return b.originalStart.localeCompare(a.originalStart) || a.eventId - b.eventId;
    });

  const totalReruns = allEventsCache.filter(e => e.status === 'rerun').length;
  document.getElementById('ev-count').textContent = `Showing ${filtered.length} of ${allEventsCache.length} event(s) · ${totalReruns} re-run active`;
  const wrap = document.getElementById('ev-list');
  wrap.replaceChildren();
  for (const ev of filtered) {
    const cat = classifyEventType(ev.eventType);
    const row = document.createElement('div');
    row.className = 'card';
    row.style.cssText = 'padding:10px 14px;display:flex;justify-content:space-between;align-items:center;gap:12px;';
    const left = document.createElement('div');
    left.style.cssText = 'display:flex;align-items:center;gap:12px;min-width:0;flex:1;';
    if (cat.key === 'story') {
      const thumb = document.createElement('img');
      thumb.src = `/sandbox/events/thumb/${ev.eventId}.png`;
      thumb.alt = ev.name;
      thumb.loading = 'lazy';
      thumb.style.cssText = 'width:130px;height:56px;object-fit:cover;border-radius:6px;flex-shrink:0;background:#1a1c23;';
      thumb.onerror = () => { thumb.style.display = 'none'; };
      left.appendChild(thumb);
    }
    const info = document.createElement('div');
    info.style.minWidth = '0';
    const title = document.createElement('div');
    title.style.fontWeight = '500';
    title.textContent = `${ev.name} (#${ev.eventId})`;
    const meta = document.createElement('div');
    meta.className = 'hint';
    const label = ev.status === 'rerun' ? `RERUN ON (from ${ev.rerunStart.slice(0,10)})` : ev.status.toUpperCase();
    meta.textContent = `[${cat.label}] ${ev.originalStart} → ${ev.originalEnd} (${ev.durationDays}d) · ${label}`;
    info.appendChild(title);
    info.appendChild(meta);
    left.appendChild(info);
    const actions = document.createElement('div');
    actions.style.cssText = 'display:flex;gap:6px;flex-shrink:0;';
    if (ev.eventType !== 5 && ev.eventType !== 12 && ev.eventType !== 14) {
      const rstBtn = document.createElement('button');
      rstBtn.className = 'btn btn-quiet';
      rstBtn.textContent = 'Reset Clear';
      rstBtn.onclick = () => resetEventProgress(ev.eventId);
      actions.appendChild(rstBtn);
    }
    const btn = document.createElement('button');
    btn.className = ev.status === 'rerun' ? 'btn btn-quiet' : 'btn';
    btn.textContent = ev.status === 'rerun' ? 'Reset' : 'Re-run Today';
    btn.onclick = () => toggleEventRerun(ev.eventId, ev.status !== 'rerun');
    actions.appendChild(btn);
    row.appendChild(left);
    row.appendChild(actions);
    wrap.appendChild(row);
  }
}

async function toggleEventRerun(eventId, enabled) {
  try {
    await apiPost('/sandbox/events/rerun', { eventId, enabled });
    toast(enabled ? `Event #${eventId} set to re-run today — restart game to apply` : `Event #${eventId} restored to original dates`);
    await loadEvents();
  } catch (err) {
    toast(`Failed: ${err.message}`);
  }
}

async function resetEventProgress(eventId) {
  try {
    const res = await apiPost('/sandbox/events/reset-progress', { eventId });
    const data = await res.json();
    toast(`Reset ${data.resetCount} stage group(s) for event #${eventId} — restart game to replay`);
  } catch (err) {
    toast(`Failed: ${err.message}`);
  }
}

async function resetAllEvents() {
  try {
    await apiPost('/sandbox/events/reset', {});
    toast('All event overrides cleared — restart game to apply');
    await loadEvents();
  } catch (err) {
    toast(`Failed: ${err.message}`);
  }
}

let disableMosaicEnabled = false;

async function loadQolSettings() {
  try {
    const res = await fetch('/sandbox/qol');
    if (!res.ok) throw new Error(`HTTP ${res.status}`);
    const d = await res.json();
    disableMosaicEnabled = !!d.disableMosaic;
    document.getElementById('mosaic-status').textContent = disableMosaicEnabled ? 'ON (restart game to apply)' : 'OFF (default)';
    document.getElementById('mosaic-toggle-btn').textContent = disableMosaicEnabled ? 'Turn OFF' : 'Turn ON';
  } catch (err) {
    document.getElementById('mosaic-status').textContent = `Error: ${err.message}`;
  }
}

async function toggleDisableMosaic() {
  try {
    const next = !disableMosaicEnabled;
    await apiPost('/sandbox/qol/toggle', { disableMosaic: next });
    toast(`Disable Dynamic Mosaic turned ${next ? 'ON' : 'OFF'} — restart game to apply`);
    await loadQolSettings();
  } catch (err) {
    toast(`Failed to toggle Disable Mosaic: ${err.message}`);
  }
}

let jpCollabEnabled = false;

async function loadJpCollab() {
  try {
    const res = await fetch('/sandbox/jp-collab');
    if (!res.ok) throw new Error(`HTTP ${res.status}`);
    const d = await res.json();
    jpCollabEnabled = !!d.enabled;
    document.getElementById('jp-status').textContent = jpCollabEnabled ? 'ON (restart game to apply)' : 'OFF (safe default)';
    const btn = document.getElementById('jp-toggle-btn');
    btn.textContent = jpCollabEnabled ? 'Turn OFF' : 'Turn ON';
    const wrap = document.getElementById('jp-entries');
    wrap.replaceChildren();
    for (const e of (d.entries || [])) {
      const row = document.createElement('div');
      row.className = 'card';
      row.style.padding = '10px 14px';
      const title = document.createElement('div');
      title.style.fontWeight = '500';
      title.textContent = `[${e.kind}] ${e.label} (${e.id})`;
      const note = document.createElement('div');
      note.className = 'hint';
      note.textContent = e.notes || '';
      row.appendChild(title);
      row.appendChild(note);
      wrap.appendChild(row);
    }
  } catch (err) {
    document.getElementById('jp-status').textContent = `Error: ${err.message}`;
  }
}

async function toggleJpCollab() {
  try {
    const next = !jpCollabEnabled;
    await apiPost('/sandbox/jp-collab/toggle', { enabled: next });
    toast(`JP Preview turned ${next ? 'ON' : 'OFF'} — restart game to apply`);
    await loadJpCollab();
  } catch (err) {
    toast(`Failed to toggle JP Preview: ${err.message}`);
  }
}

async function loadMainQuest() {
  const res = await fetch('/sandbox/main-quest');
  if (!res.ok) return;
  const d = await res.json();
  document.getElementById('mq-normal').textContent = `${d.normalSeq} / ${d.normalMax}`;
  document.getElementById('mq-hard').textContent = `${d.hardSeq} / ${d.hardMax}`;
}

async function resetMainQuest() {
  if (!confirm('Reset Main Quest (Normal & Hard) progress back to 0?')) return;
  const res = await fetch('/sandbox/main-quest/reset', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' });
  if (res.ok) {
    toast('Main Quest reset to stage 0');
    loadMainQuest();
  }
}

async function clearAllMainQuest() {
  if (!confirm('Mark all Main Quest (Normal & Hard) stages and battles as cleared?')) return;
  const res = await fetch('/sandbox/main-quest/clear-all', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' });
  if (res.ok) {
    toast('All Main Quest battles marked cleared');
    loadMainQuest();
  }
}

async function skipNextMainQuest() {
  const res = await fetch('/sandbox/main-quest/advance', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' });
  if (res.ok) {
    toast('Cleared next Main Quest Normal stage (+1)');
    loadMainQuest();
  }
}

qEl.addEventListener('keydown', e => { if (e.key === 'Enter') loadAll(); });
loadAll();
loadMainQuest();
</script>
</body>
</html>
""";
}
