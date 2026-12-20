using PrivateServer.Codec;
using PrivateServer.State;

namespace PrivateServer.Endpoints;

public sealed record ChoiceOptionDto(long SelectionId, string Text);

public sealed record BranchChoiceViewDto(
    long SceneId,
    long BranchMasterId,
    long? SelectedSelectionId,
    IReadOnlyList<ChoiceOptionDto> Options);

public static class ChoicesUiEndpoints
{
    public static IEndpointRouteBuilder MapChoicesUiEndpoints(
        this IEndpointRouteBuilder app,
        string masterDataPath)
    {
        var catalogGate = new object();
        Dictionary<long, List<ChoiceOptionDto>>? cachedOptionsByBranch = null;

        Dictionary<long, List<ChoiceOptionDto>> GetCatalog()
        {
            if (cachedOptionsByBranch is not null)
            {
                return cachedOptionsByBranch;
            }

            lock (catalogGate)
            {
                if (cachedOptionsByBranch is not null)
                {
                    return cachedOptionsByBranch;
                }

                cachedOptionsByBranch = File.Exists(masterDataPath)
                    ? LoadBranchOptionsFromMaster(masterDataPath)
                    : new Dictionary<long, List<ChoiceOptionDto>>();
                return cachedOptionsByBranch;
            }
        }

        app.MapGet("/sandbox/choices/catalog", (string? q, SaveStore saveStore) =>
        {
            Dictionary<long, List<ChoiceOptionDto>> catalog = GetCatalog();
            IReadOnlyList<SceneBranchRecord> saved = saveStore.GetSceneBranches();
            var savedByBranch = saved.ToDictionary(b => b.BranchMasterId);

            if (!string.IsNullOrWhiteSpace(q))
            {
                string term = q.Trim();
                var matches = new List<BranchChoiceViewDto>();
                foreach ((long branchId, List<ChoiceOptionDto> opts) in catalog.OrderBy(k => k.Key))
                {
                    bool hit = branchId.ToString().Contains(term, StringComparison.OrdinalIgnoreCase)
                        || opts.Any(o => o.Text.Contains(term, StringComparison.OrdinalIgnoreCase));
                    if (!hit)
                    {
                        continue;
                    }

                    savedByBranch.TryGetValue(branchId, out SceneBranchRecord? rec);
                    matches.Add(new BranchChoiceViewDto(
                        rec?.SceneId ?? 0,
                        branchId,
                        rec?.SelectionId,
                        opts));

                    if (matches.Count >= 40)
                    {
                        break;
                    }
                }

                return Results.Json(matches);
            }

            var savedViews = saved.Select(rec =>
            {
                catalog.TryGetValue(rec.BranchMasterId, out List<ChoiceOptionDto>? opts);
                return new BranchChoiceViewDto(
                    rec.SceneId,
                    rec.BranchMasterId,
                    rec.SelectionId,
                    opts ?? new List<ChoiceOptionDto> { new(rec.SelectionId, $"Option {rec.SelectionId}") });
            }).ToList();

            return Results.Json(savedViews);
        });

        app.MapGet("/sandbox/choices-ui", () => Results.Content(ChoicesUiHtml, "text/html; charset=utf-8"));

        return app;
    }

    public static Dictionary<long, List<ChoiceOptionDto>> LoadBranchOptionsFromMaster(string masterDataPath)
    {
        MasterDataPackage pkg = ApiEnvelope.DecodeMasterDataFile(masterDataPath);
        return ExtractBranchOptions(pkg.Objects);
    }

    public static Dictionary<long, List<ChoiceOptionDto>> ExtractBranchOptions(IReadOnlyList<object?> objects)
    {
        var map = new Dictionary<long, List<ChoiceOptionDto>>();
        foreach (object? entry in objects)
        {
            if (entry is not object?[] tagged || tagged.Length < 2 ||
                !TryToLong(tagged[0], out long tag) || tag != 12 ||
                tagged[1] is not object?[] row || row.Length < 3 ||
                !TryToLong(row[0], out long selId) ||
                !TryToLong(row[1], out long branchId))
            {
                continue;
            }

            string text = Convert.ToString(row[2]) ?? $"Option {selId}";
            if (!map.TryGetValue(branchId, out List<ChoiceOptionDto>? list))
            {
                list = new List<ChoiceOptionDto>();
                map[branchId] = list;
            }

            list.Add(new ChoiceOptionDto(selId, text));
        }

        foreach (List<ChoiceOptionDto> list in map.Values)
        {
            list.Sort((a, b) => a.SelectionId.CompareTo(b.SelectionId));
        }

        return map;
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
<title>GardenSandbox — Story Choices</title>
<style>
  body { font-family: "Segoe UI", system-ui, sans-serif; background: #0f172a; color: #e2e8f0; margin: 0; padding: 24px; }
  .wrap { max-width: 820px; margin: 0 auto; }
  h1 { margin: 0 0 6px; font-size: 22px; color: #f8fafc; }
  .sub { color: #94a3b8; font-size: 13px; margin-bottom: 18px; }
  .bar { display: flex; gap: 10px; margin-bottom: 18px; flex-wrap: wrap; }
  input[type=text] { flex: 1; min-width: 220px; padding: 9px 12px; border-radius: 8px; border: 1px solid #334155; background: #1e293b; color: #f8fafc; font-size: 14px; }
  button { padding: 8px 14px; border-radius: 8px; border: 1px solid #334155; background: #1e293b; color: #e2e8f0; cursor: pointer; font-size: 13px; }
  button:hover { background: #334155; }
  button.primary { background: #2563eb; border-color: #2563eb; color: #fff; }
  button.primary:hover { background: #1d4ed8; }
  button.danger { background: #7f1d1d; border-color: #991b1b; color: #fee2e2; }
  button.danger:hover { background: #991b1b; }
  .card { background: #1e293b; border: 1px solid #334155; border-radius: 10px; padding: 14px 16px; margin-bottom: 12px; }
  .meta { font-size: 12px; color: #94a3b8; margin-bottom: 10px; display: flex; justify-content: space-between; align-items: center; }
  .opts { display: flex; flex-wrap: wrap; gap: 8px; }
  .opt { padding: 7px 12px; border-radius: 8px; border: 1px solid #475569; background: #0f172a; color: #e2e8f0; cursor: pointer; }
  .opt.selected { background: #0ea5e9; border-color: #38bdf8; color: #082f49; font-weight: 600; }
  .empty { color: #94a3b8; padding: 18px; text-align: center; background: #1e293b; border-radius: 10px; border: 1px dashed #334155; }
  .toast { position: fixed; bottom: 18px; right: 18px; background: #0284c7; color: #fff; padding: 10px 16px; border-radius: 8px; font-size: 13px; display: none; }
</style>
</head>
<body>
<div class="wrap">
  <h1>Story Choices Manager</h1>
  <div class="sub">Pick or reset dialogue choices saved in <code>private_save.json</code>. Restart the game or re-enter the episode after changing a choice.</div>
  <div class="bar">
    <input id="q" type="text" placeholder="Search all story choices (e.g. Rami, Shirona, branch ID)..." />
    <button class="primary" onclick="search()">Search</button>
    <button onclick="showSaved()">Saved Choices</button>
    <button class="danger" onclick="resetAll()">Reset All</button>
  </div>
  <div id="list"></div>
</div>
<div id="toast" class="toast"></div>
<script>
const listEl = document.getElementById('list');
const qEl = document.getElementById('q');
const toastEl = document.getElementById('toast');
let lastQuery = '';

function toast(msg) {
  toastEl.textContent = msg;
  toastEl.style.display = 'block';
  setTimeout(() => toastEl.style.display = 'none', 2200);
}

async function load(query = '') {
  lastQuery = query;
  const url = query ? `/sandbox/choices/catalog?q=${encodeURIComponent(query)}` : '/sandbox/choices/catalog';
  const res = await fetch(url);
  const items = await res.json();
  render(items, !!query);
}

function render(items, isSearch) {
  listEl.replaceChildren();
  if (!items.length) {
    const empty = document.createElement('div');
    empty.className = 'empty';
    empty.textContent = isSearch
      ? 'No matching story choices found.'
      : 'No saved story choices yet. Play an episode with a choice, or search above to pre-select one.';
    listEl.appendChild(empty);
    return;
  }

  for (const item of items) {
    const card = document.createElement('div');
    card.className = 'card';

    const meta = document.createElement('div');
    meta.className = 'meta';
    const label = document.createElement('span');
    label.textContent = item.sceneId
      ? `Branch ${item.branchMasterId} · Scene ${item.sceneId}`
      : `Branch ${item.branchMasterId}`;
    meta.appendChild(label);

    if (item.selectedSelectionId != null) {
      const resetBtn = document.createElement('button');
      resetBtn.textContent = 'Reset';
      resetBtn.onclick = () => resetBranch(item.branchMasterId);
      meta.appendChild(resetBtn);
    }

    const opts = document.createElement('div');
    opts.className = 'opts';
    for (const o of item.options) {
      const btn = document.createElement('button');
      btn.className = 'opt' + (o.selectionId === item.selectedSelectionId ? ' selected' : '');
      btn.textContent = o.text;
      btn.title = `Selection ID ${o.selectionId}`;
      btn.onclick = () => setChoice(item.sceneId || 0, item.branchMasterId, o.selectionId, o.text);
      opts.appendChild(btn);
    }

    card.appendChild(meta);
    card.appendChild(opts);
    listEl.appendChild(card);
  }
}

async function setChoice(sceneId, branchMasterId, selectionId, text) {
  await fetch('/sandbox/choices/set', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ sceneId, branchMasterId, selectionId }),
  });
  toast(`Saved: ${text}`);
  load(lastQuery);
}

async function resetBranch(branchMasterId) {
  await fetch('/sandbox/choices/reset', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ branchMasterId }),
  });
  toast(`Reset branch ${branchMasterId}`);
  load(lastQuery);
}

async function resetAll() {
  if (!confirm('Reset ALL saved story choices?')) return;
  await fetch('/sandbox/choices/reset', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: '{}',
  });
  toast('All story choices reset');
  load('');
}

function search() { load(qEl.value.trim()); }
function showSaved() { qEl.value = ''; load(''); }
qEl.addEventListener('keydown', e => { if (e.key === 'Enter') search(); });
load();
</script>
</body>
</html>
""";
}
