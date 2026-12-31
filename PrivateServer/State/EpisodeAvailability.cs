using System.Text.Json;
using System.Text.RegularExpressions;
using MessagePack;
using PrivateServer.Codec;

namespace PrivateServer.State;

public enum EpisodeBinStatus
{
    Missing,
    GitHub,
    Local,
}

/// <summary>
/// Annotates EpisodeMaster (tag 8) titles in memory when serving local master_data.bin
/// so players can immediately see in-game whether an episode's .bin is [Local], [GitHub], or [Missing].
/// </summary>
public static partial class EpisodeAvailability
{
    private static readonly TimeSpan RemoteCacheTtl = TimeSpan.FromMinutes(15);
    private static readonly object CacheLock = new();
    private static string? _cachedBaseUrl;
    private static DateTimeOffset _cachedAtUtc;
    private static HashSet<long>? _cachedGitHubSceneIds;
    private static HashSet<long>? _cachedMissingFromGitHubIds;
    private static Dictionary<long, EpisodeBinStatus> _memoryStatusById = new();

    public static void SetMemoryAvailability(IReadOnlyDictionary<long, EpisodeBinStatus> map)
    {
        lock (CacheLock)
        {
            _memoryStatusById = new Dictionary<long, EpisodeBinStatus>(map);
        }
    }

    public static DateTimeOffset GetMemoryReceivedAt(long memoryMasterId, DateTimeOffset nowUtc)
    {
        EpisodeBinStatus status;
        lock (CacheLock)
        {
            if (!_memoryStatusById.TryGetValue(memoryMasterId, out status))
            {
                return nowUtc;
            }
        }

        // Descending "Date Acquired" sort puts newest first:
        // [Local] at the top -> [GitHub] in the middle -> [Missing] at the bottom.
        double tierDays = status switch
        {
            EpisodeBinStatus.Local => -1,
            EpisodeBinStatus.GitHub => -100,
            _ => -1000,
        };

        return nowUtc.AddDays(tierDays).AddSeconds(-memoryMasterId);
    }

    [GeneratedRegex(@"^\|\s*(\d+)\.bin\s*\|", RegexOptions.Multiline)]
    private static partial Regex MissingSceneRowRegex();

    public static HashSet<long> ParseGitHubTreeSceneIds(string json)
    {
        var ids = new HashSet<long>();
        if (string.IsNullOrWhiteSpace(json))
        {
            return ids;
        }

        using JsonDocument doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("tree", out JsonElement tree) ||
            tree.ValueKind != JsonValueKind.Array)
        {
            return ids;
        }

        foreach (JsonElement item in tree.EnumerateArray())
        {
            if (item.TryGetProperty("path", out JsonElement pathProp) &&
                pathProp.ValueKind == JsonValueKind.String)
            {
                string? path = pathProp.GetString();
                if (path is not null &&
                    path.StartsWith("scenes/", StringComparison.OrdinalIgnoreCase) &&
                    path.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
                {
                    string stem = path["scenes/".Length..^4];
                    if (long.TryParse(stem, out long sceneId))
                    {
                        ids.Add(sceneId);
                    }
                }
            }
        }

        return ids;
    }

    public static HashSet<long> ParseScenesIndexText(string text)
    {
        var ids = new HashSet<long>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return ids;
        }

        foreach (string rawLine in text.Split('\n'))
        {
            string line = rawLine.Trim();
            if (line.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
            {
                line = line[..^4];
            }

            if (long.TryParse(line, out long sceneId))
            {
                ids.Add(sceneId);
            }
        }

        return ids;
    }

    public static HashSet<long> ParseMissingScenesMarkdown(string markdown)
    {
        var ids = new HashSet<long>();
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return ids;
        }

        foreach (Match m in MissingSceneRowRegex().Matches(markdown))
        {
            if (long.TryParse(m.Groups[1].Value, out long sceneId))
            {
                ids.Add(sceneId);
            }
        }

        return ids;
    }

    public static async Task<(HashSet<long>? GitHubSceneIds, HashSet<long>? MissingSceneIds)>
        GetRemoteSceneAvailabilityAsync(
            string? communityScenesBaseUrl,
            IHttpClientFactory httpClientFactory,
            CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(communityScenesBaseUrl))
        {
            return (null, null);
        }

        lock (CacheLock)
        {
            if (string.Equals(_cachedBaseUrl, communityScenesBaseUrl, StringComparison.Ordinal) &&
                DateTimeOffset.UtcNow - _cachedAtUtc < RemoteCacheTtl &&
                (_cachedGitHubSceneIds is not null || _cachedMissingFromGitHubIds is not null))
            {
                return (_cachedGitHubSceneIds, _cachedMissingFromGitHubIds);
            }
        }

        HashSet<long>? treeIds = null;
        HashSet<long>? missingIds = null;

        if (TryBuildGitHubUrls(communityScenesBaseUrl, out string missingMdUrl, out string treeApiUrl))
        {
            HttpClient client = httpClientFactory.CreateClient("CdnUpstream");

            // 1. Prefer exact scenes_index.txt (raw.githubusercontent.com — no API rate limit, zero false positives).
            string indexUrl = missingMdUrl.Replace("/MISSING_SCENES.md", "/scenes_index.txt", StringComparison.Ordinal);
            if (!string.Equals(indexUrl, missingMdUrl, StringComparison.Ordinal))
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, indexUrl);
                    using HttpResponseMessage resp = await client.SendAsync(req, ct).ConfigureAwait(false);
                    if (resp.IsSuccessStatusCode)
                    {
                        string text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                        HashSet<long> parsed = ParseScenesIndexText(text);
                        if (parsed.Count > 0)
                        {
                            treeIds = parsed;
                        }
                    }
                }
                catch
                {
                }
            }

            // 2. Fallback to MISSING_SCENES.md if scenes_index.txt was unavailable.
            if (treeIds is null)
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, missingMdUrl);
                    using HttpResponseMessage resp = await client.SendAsync(req, ct).ConfigureAwait(false);
                    if (resp.IsSuccessStatusCode)
                    {
                        string md = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                        missingIds = ParseMissingScenesMarkdown(md);
                    }
                }
                catch
                {
                }
            }

            if (treeIds is null && missingIds is null)
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, treeApiUrl);
                    req.Headers.UserAgent.ParseAdd("GardenSandbox/1.0");
                    using HttpResponseMessage resp = await client.SendAsync(req, ct).ConfigureAwait(false);
                    if (resp.IsSuccessStatusCode)
                    {
                        string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                        treeIds = ParseGitHubTreeSceneIds(json);
                    }
                }
                catch
                {
                }
            }
        }

        lock (CacheLock)
        {
            _cachedBaseUrl = communityScenesBaseUrl;
            _cachedAtUtc = DateTimeOffset.UtcNow;
            _cachedGitHubSceneIds = treeIds;
            _cachedMissingFromGitHubIds = missingIds;
        }

        return (treeIds, missingIds);
    }

    public static bool TryBuildGitHubUrls(
        string communityScenesBaseUrl,
        out string missingMdUrl,
        out string treeApiUrl)
    {
        missingMdUrl = string.Empty;
        treeApiUrl = string.Empty;
        if (!Uri.TryCreate(communityScenesBaseUrl.TrimEnd('/'), UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        // Expected format: https://raw.githubusercontent.com/{owner}/{repo}/{branch}/scenes
        if (string.Equals(uri.Host, "raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase))
        {
            string[] segs = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segs.Length >= 3)
            {
                string owner = segs[0];
                string repo = segs[1];
                string branch = segs[2];
                missingMdUrl = $"https://raw.githubusercontent.com/{owner}/{repo}/{branch}/MISSING_SCENES.md";
                treeApiUrl = $"https://api.github.com/repos/{owner}/{repo}/git/trees/{branch}?recursive=1";
                return true;
            }
        }

        return false;
    }

    public static HashSet<long> ScanLocalSceneIds(string scenesDir)
    {
        var ids = new HashSet<long>();
        if (!Directory.Exists(scenesDir))
        {
            return ids;
        }

        foreach (string file in Directory.EnumerateFiles(scenesDir, "*.bin", SearchOption.TopDirectoryOnly))
        {
            if (long.TryParse(Path.GetFileNameWithoutExtension(file), out long id))
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    public static byte[] AnnotateMasterDataBytes(
        byte[] rawMasterBytes,
        IReadOnlySet<long> localSceneIds,
        IReadOnlySet<long>? gitHubSceneIds,
        IReadOnlySet<long>? missingFromGitHubIds,
        bool enableJpCollabPreview = false,
        IReadOnlyDictionary<long, string>? eventReruns = null)
    {
        MasterDataPackage pkg = ApiEnvelope.DecodeMasterData(rawMasterBytes);
        IReadOnlyList<object?> objects = pkg.Objects;

        // Map EpisodeMasterId -> SceneIds (Tag 13 SceneMaster: [0:Id, 1:EpisodeMasterId, ...])
        var scenesByEpisode = new Dictionary<long, List<long>>();
        foreach (object? entry in objects)
        {
            if (entry is object?[] tagged && tagged.Length >= 2 &&
                TryToLong(tagged[0], out long tag) && tag == 13 &&
                tagged[1] is object?[] row && row.Length >= 2 &&
                TryToLong(row[0], out long sceneId) &&
                TryToLong(row[1], out long epId))
            {
                if (!scenesByEpisode.TryGetValue(epId, out List<long>? list))
                {
                    list = new List<long>();
                    scenesByEpisode[epId] = list;
                }

                list.Add(sceneId);
            }
        }

        var objectList = objects is List<object?> existingList ? existingList : new List<object?>(objects);
        bool changed = JpCollabOverlay.Apply(objectList, scenesByEpisode.ContainsKey, enableJpCollabPreview);
        changed |= EventScheduleOverlay.Apply(objectList, eventReruns);
        objects = objectList;
        var memoryStatus = new Dictionary<long, EpisodeBinStatus>();
        foreach (object? entry in objects)
        {
            if (entry is not object?[] tagged || tagged.Length < 2 ||
                !TryToLong(tagged[0], out long tag) || tag != 8 ||
                tagged[1] is not object?[] row || row.Length < 4 ||
                !TryToLong(row[0], out long epId))
            {
                continue;
            }

            if (epId < 400_000 || epId >= 600_000)
            {
                continue;
            }

            if (!scenesByEpisode.TryGetValue(epId, out List<long>? epScenes) || epScenes.Count == 0)
            {
                continue;
            }

            EpisodeBinStatus status = ClassifyEpisode(epScenes, localSceneIds, gitHubSceneIds, missingFromGitHubIds);
            string prefix = status switch
            {
                EpisodeBinStatus.Local => "[Local] ",
                EpisodeBinStatus.GitHub => "[GitHub] ",
                _ => "[Missing] ",
            };

            string title = Convert.ToString(row[3]) ?? string.Empty;
            int targetIdx = !string.IsNullOrWhiteSpace(title) ? 3 : 2;
            string current = Convert.ToString(row[targetIdx]) ?? string.Empty;
            if (!current.StartsWith("[Local] ", StringComparison.Ordinal) &&
                !current.StartsWith("[GitHub] ", StringComparison.Ordinal) &&
                !current.StartsWith("[Missing] ", StringComparison.Ordinal))
            {
                row[targetIdx] = prefix + current;
                changed = true;
            }

            // Reorder row[4] (Order) so any client sort by Order puts [Local] -> [GitHub] -> [Missing].
            if (row.Length > 4 && TryToLong(row[4], out long origOrder) && origOrder >= 0 && origOrder < 100_000)
            {
                long tierOffset = status switch
                {
                    EpisodeBinStatus.Local => 0,
                    EpisodeBinStatus.GitHub => 100_000,
                    _ => 200_000,
                };
                long newOrder = tierOffset + origOrder;
                if (newOrder != origOrder)
                {
                    row[4] = newOrder;
                    changed = true;
                }
            }

            // Map owning MemoryMasterId (row[10] for 40*, row[7] for 50*) -> best availability status
            // so SaveStore can stamp Memory.ReceivedAt for the in-game "Date Acquired" sort.
            int memIdx = epId < 500_000 ? 10 : 7;
            if (row.Length > memIdx && TryToLong(row[memIdx], out long memId) && memId > 0)
            {
                if (!memoryStatus.TryGetValue(memId, out EpisodeBinStatus existing) || status > existing)
                {
                    memoryStatus[memId] = status;
                }
            }
        }

        if (memoryStatus.Count > 0)
        {
            SetMemoryAvailability(memoryStatus);
        }

        if (!changed)
        {
            return rawMasterBytes;
        }

        return MessagePackSerializer.Serialize(
            new object?[] { objects, pkg.Version },
            ApiEnvelope.CompressedOptions);
    }

    public static EpisodeBinStatus ClassifyEpisode(
        IReadOnlyList<long> epSceneIds,
        IReadOnlySet<long> localSceneIds,
        IReadOnlySet<long>? gitHubSceneIds,
        IReadOnlySet<long>? missingFromGitHubIds)
    {
        if (epSceneIds.All(localSceneIds.Contains))
        {
            return EpisodeBinStatus.Local;
        }

        if (gitHubSceneIds is not null)
        {
            if (epSceneIds.All(id => localSceneIds.Contains(id) || gitHubSceneIds.Contains(id)))
            {
                return EpisodeBinStatus.GitHub;
            }

            return EpisodeBinStatus.Missing;
        }

        if (missingFromGitHubIds is not null)
        {
            if (epSceneIds.All(id => localSceneIds.Contains(id) || !missingFromGitHubIds.Contains(id)))
            {
                return EpisodeBinStatus.GitHub;
            }

            return EpisodeBinStatus.Missing;
        }

        return EpisodeBinStatus.Missing;
    }

    private static bool TryToLong(object? val, out long result)
    {
        switch (val)
        {
            case long l:
                result = l;
                return true;
            case ulong ul when ul <= long.MaxValue:
                result = (long)ul;
                return true;
            case int i:
                result = i;
                return true;
            case uint ui:
                result = ui;
                return true;
            case short s:
                result = s;
                return true;
            case ushort us:
                result = us;
                return true;
            case byte b:
                result = b;
                return true;
            case sbyte sb:
                result = sb;
                return true;
            default:
                result = 0;
                return false;
        }
    }
}
