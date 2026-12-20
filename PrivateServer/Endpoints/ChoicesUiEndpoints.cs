using PrivateServer.Codec;
using PrivateServer.State;

namespace PrivateServer.Endpoints;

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

        app.MapGet("/sandbox/choices-ui", () => Results.Content(ChoicesUiHtml, "text/html; charset=utf-8"));

        return app;
    }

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
            if (raw.Length >= 2 && raw[0] == 0x1F && raw[1] == 0x8B)
            {
                using var input = new MemoryStream(raw);
                using var gz = new System.IO.Compression.GZipStream(input, System.IO.Compression.CompressionMode.Decompress);
                using var output = new MemoryStream();
                gz.CopyTo(output);
                raw = output.ToArray();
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
        catch
        {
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
<title>GardenSandbox — Story Choices by Chapter</title>
<style>
  body { font-family: "Segoe UI", system-ui, sans-serif; background: #0f172a; color: #e2e8f0; margin: 0; padding: 24px; }
  .wrap { max-width: 900px; margin: 0 auto; }
  h1 { margin: 0 0 6px; font-size: 22px; color: #f8fafc; }
  .sub { color: #94a3b8; font-size: 13px; margin-bottom: 16px; }
  .tabs { display: flex; gap: 8px; flex-wrap: wrap; margin-bottom: 12px; }
  .tab { padding: 7px 14px; border-radius: 8px; border: 1px solid #334155; background: #1e293b; color: #cbd5e1; cursor: pointer; font-size: 13px; }
  .tab.active { background: #2563eb; border-color: #3b82f6; color: #fff; font-weight: 600; }
  .bar { display: flex; gap: 10px; margin-bottom: 18px; flex-wrap: wrap; }
  input[type=text] { flex: 1; min-width: 220px; padding: 9px 12px; border-radius: 8px; border: 1px solid #334155; background: #1e293b; color: #f8fafc; font-size: 14px; }
  button { padding: 8px 14px; border-radius: 8px; border: 1px solid #334155; background: #1e293b; color: #e2e8f0; cursor: pointer; font-size: 13px; }
  button:hover { background: #334155; }
  button.primary { background: #2563eb; border-color: #2563eb; color: #fff; }
  button.danger { background: #7f1d1d; border-color: #991b1b; color: #fee2e2; }
  .chapter { margin-bottom: 20px; }
  .chapter-title { font-size: 15px; font-weight: 700; color: #7dd3fc; margin: 0 0 8px; padding-bottom: 4px; border-bottom: 1px solid #334155; }
  .card { background: #1e293b; border: 1px solid #334155; border-radius: 10px; padding: 12px 15px; margin-bottom: 10px; display: flex; gap: 14px; align-items: flex-start; }
  .thumb { width: 168px; height: 95px; object-fit: cover; border-radius: 8px; border: 1px solid #334155; background: #0f172a; flex-shrink: 0; }
  .card-body { flex: 1; min-width: 0; }
  .meta { font-size: 13px; color: #e2e8f0; margin-bottom: 8px; display: flex; justify-content: space-between; align-items: center; gap: 8px; }
  .badge { font-size: 11px; color: #94a3b8; font-weight: 400; margin-left: 8px; }
  .badge.saved { color: #38bdf8; }
  .opts { display: flex; flex-wrap: wrap; gap: 8px; }
  .opt { padding: 7px 12px; border-radius: 8px; border: 1px solid #475569; background: #0f172a; color: #e2e8f0; cursor: pointer; font-size: 13px; }
  .opt.selected { background: #0ea5e9; border-color: #38bdf8; color: #082f49; font-weight: 600; }
  .empty { color: #94a3b8; padding: 18px; text-align: center; background: #1e293b; border-radius: 10px; border: 1px dashed #334155; }
  .toast { position: fixed; bottom: 18px; right: 18px; background: #0284c7; color: #fff; padding: 10px 16px; border-radius: 8px; font-size: 13px; display: none; }
</style>
</head>
<body>
<div class="wrap">
  <h1>Main Story Choices</h1>
  <div class="sub">Only permanent choices that can normally be picked once (and affect the story) are listed in order below. Option 1 is highlighted by default until you switch it. Restart the game or re-enter the episode after changing a choice.</div>
  <div class="bar">
    <input id="q" type="text" placeholder="Filter by chapter, episode, or choice text (e.g. Rami, Shirona)..." />
    <button class="primary" onclick="load()">Search</button>
    <button class="danger" onclick="resetAll()">Reset All to Default</button>
  </div>
  <div id="count" class="sub"></div>
  <div id="list"></div>
</div>
<div id="toast" class="toast"></div>
<script>
const listEl = document.getElementById('list');
const countEl = document.getElementById('count');
const qEl = document.getElementById('q');
const toastEl = document.getElementById('toast');
let activeCat = 'main';

function toast(msg) {
  toastEl.textContent = msg;
  toastEl.style.display = 'block';
  setTimeout(() => toastEl.style.display = 'none', 2200);
}

function setCat(cat, el) {
  activeCat = cat;
  document.querySelectorAll('.tab').forEach(t => t.classList.remove('active'));
  el.classList.add('active');
  load();
}

async function load() {
  const q = qEl.value.trim();
  const params = new URLSearchParams({ category: activeCat });
  if (q) params.set('q', q);
  const res = await fetch('/sandbox/choices/catalog?' + params.toString());
  const items = await res.json();
  render(items);
}

function render(items) {
  listEl.replaceChildren();
  countEl.textContent = `${items.length} branching choice(s) shown`;
  if (!items.length) {
    const empty = document.createElement('div');
    empty.className = 'empty';
    empty.textContent = 'No branching choices match this tab/filter.';
    listEl.appendChild(empty);
    return;
  }

  const groups = new Map();
  for (const item of items) {
    const key = item.chapterId != null ? `${item.chapterId}|${item.chapterLabel}` : `x|${item.chapterLabel}`;
    if (!groups.has(key)) groups.set(key, { label: item.chapterLabel, entries: [] });
    groups.get(key).entries.push(item);
  }

  for (const group of groups.values()) {
    const sec = document.createElement('div');
    sec.className = 'chapter';
    const title = document.createElement('div');
    title.className = 'chapter-title';
    title.textContent = group.label;
    sec.appendChild(title);

    for (const item of group.entries) {
      const card = document.createElement('div');
      card.className = 'card';

      if (item.episodeId) {
        const img = document.createElement('img');
        img.className = 'thumb';
        img.loading = 'lazy';
        img.alt = item.episodeLabel;
        img.src = `/sandbox/choices/thumb/${item.episodeId}.png`;
        img.onerror = () => { img.style.display = 'none'; };
        card.appendChild(img);
      }

      const body = document.createElement('div');
      body.className = 'card-body';

      const meta = document.createElement('div');
      meta.className = 'meta';
      const left = document.createElement('span');
      left.textContent = item.episodeLabel;
      const badge = document.createElement('span');
      badge.className = 'badge' + (item.isExplicitlySaved ? ' saved' : '');
      badge.textContent = item.isExplicitlySaved ? 'Custom' : 'Default (Option 1)';
      left.appendChild(badge);
      meta.appendChild(left);

      if (item.isExplicitlySaved) {
        const resetBtn = document.createElement('button');
        resetBtn.textContent = 'Reset to Default';
        resetBtn.onclick = () => resetBranch(item.branchMasterId);
        meta.appendChild(resetBtn);
      }

      body.appendChild(meta);

      if (item.previewText) {
        const prev = document.createElement('div');
        prev.className = 'sub';
        prev.style.marginBottom = '8px';
        prev.textContent = `"${item.previewText}"`;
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
      sec.appendChild(card);
    }

    listEl.appendChild(sec);
  }
}

async function setChoice(sceneId, branchMasterId, selectionId, text) {
  await fetch('/sandbox/choices/set', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ sceneId, branchMasterId, selectionId }),
  });
  toast(`Saved: ${text}`);
  load();
}

async function resetBranch(branchMasterId) {
  await fetch('/sandbox/choices/reset', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ branchMasterId }),
  });
  toast(`Reset branch ${branchMasterId} to Option 1`);
  load();
}

async function resetAll() {
  if (!confirm('Reset ALL saved story choices back to default (Option 1)?')) return;
  await fetch('/sandbox/choices/reset', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: '{}',
  });
  toast('All story choices reset to default');
  load();
}

qEl.addEventListener('keydown', e => { if (e.key === 'Enter') load(); });
load();
</script>
</body>
</html>
""";
}
