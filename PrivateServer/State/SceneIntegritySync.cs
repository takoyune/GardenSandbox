using System.Security.Cryptography;

namespace PrivateServer.State;

/// <summary>
/// Verifies locally cached episode scene .bin files against GardenSandbox-Scenes' scenes_sha256.txt
/// manifest and automatically re-downloads any mismatched/outdated copies (e.g. old 1035*.bin fillers).
/// </summary>
public static class SceneIntegritySync
{
    public sealed record ManifestEntry(string SceneId, string Sha256Hex, long SizeBytes);

    public sealed record SyncReport(int Checked, int Replaced, int Failed, int SkippedMissing);

    public static Dictionary<string, ManifestEntry> ParseManifest(string manifestText)
    {
        var result = new Dictionary<string, ManifestEntry>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(manifestText))
        {
            return result;
        }

        foreach (string rawLine in manifestText.Split('\n'))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                continue;
            }

            string id = parts[0];
            string hash = parts[1].ToLowerInvariant();
            long size = parts.Length >= 3 && long.TryParse(parts[2], out long parsed) ? parsed : -1L;
            if (id.Length > 0 && hash.Length == 64 && id.All(char.IsDigit))
            {
                result[id] = new ManifestEntry(id, hash, size);
            }
        }

        return result;
    }

    public static string ComputeSha256Hex(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public static async Task<SyncReport> VerifyAndRepairAsync(
        string scenesDir,
        string manifestUrl,
        string scenesBaseUrl,
        HttpClient httpClient,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(scenesDir) ||
            !Directory.Exists(scenesDir) ||
            string.IsNullOrWhiteSpace(manifestUrl) ||
            string.IsNullOrWhiteSpace(scenesBaseUrl))
        {
            return new SyncReport(0, 0, 0, 0);
        }

        string manifestText;
        try
        {
            using HttpResponseMessage resp = await httpClient.GetAsync(manifestUrl, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return new SyncReport(0, 0, 0, 0);
            }

            manifestText = await resp.Content.ReadAsStringAsync(ct);
        }
        catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException)
        {
            return new SyncReport(0, 0, 0, 0);
        }

        Dictionary<string, ManifestEntry> manifest = ParseManifest(manifestText);
        if (manifest.Count == 0)
        {
            return new SyncReport(0, 0, 0, 0);
        }

        int checkedCount = 0;
        int replaced = 0;
        int failed = 0;
        int skippedMissing = 0;
        string baseUrl = scenesBaseUrl.TrimEnd('/') + "/";

        foreach (string filePath in Directory.EnumerateFiles(scenesDir, "*.bin"))
        {
            ct.ThrowIfCancellationRequested();
            string sceneId = Path.GetFileNameWithoutExtension(filePath);
            if (!manifest.TryGetValue(sceneId, out ManifestEntry? entry))
            {
                skippedMissing++;
                continue;
            }

            checkedCount++;
            byte[] localBytes;
            try
            {
                localBytes = await File.ReadAllBytesAsync(filePath, ct);
            }
            catch (IOException)
            {
                failed++;
                continue;
            }

            // Fast path: matching size + matching SHA-256 -> untouched
            if ((entry.SizeBytes < 0 || localBytes.LongLength == entry.SizeBytes) &&
                string.Equals(ComputeSha256Hex(localBytes), entry.Sha256Hex, StringComparison.Ordinal))
            {
                continue;
            }

            // Hash mismatch -> re-download and atomically replace ONLY if new bytes verify cleanly
            try
            {
                using HttpResponseMessage resp = await httpClient.GetAsync(baseUrl + sceneId + ".bin", HttpCompletionOption.ResponseHeadersRead, ct);
                if (!resp.IsSuccessStatusCode ||
                    (resp.Content.Headers.ContentLength is long len && len > BestHttpCacheSync.MaxSceneBinBytes))
                {
                    failed++;
                    continue;
                }

                await using Stream bodyStream = await resp.Content.ReadAsStreamAsync(ct);
                byte[]? freshBytes = await IoHelpers.ReadStreamBoundedAsync(bodyStream, BestHttpCacheSync.MaxSceneBinBytes, ct);
                if (freshBytes is null || freshBytes.Length == 0)
                {
                    failed++;
                    continue;
                }

                if (!string.Equals(ComputeSha256Hex(freshBytes), entry.Sha256Hex, StringComparison.Ordinal))
                {
                    failed++;
                    continue;
                }

                await IoHelpers.WriteFileAtomicAsync(filePath, freshBytes, ct);
                replaced++;
            }
            catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested) || ex is IOException)
            {
                failed++;
            }
        }

        return new SyncReport(checkedCount, replaced, failed, skippedMissing);
    }

    public static string DeriveManifestUrl(string scenesBaseUrl)
    {
        if (string.IsNullOrWhiteSpace(scenesBaseUrl))
        {
            return string.Empty;
        }

        string trimmed = scenesBaseUrl.TrimEnd('/');
        if (trimmed.EndsWith("/scenes", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed[..^"/scenes".Length] + "/scenes_sha256.txt";
        }

        return trimmed + "/scenes_sha256.txt";
    }
}
