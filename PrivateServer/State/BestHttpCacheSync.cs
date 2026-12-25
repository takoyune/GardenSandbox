using System.Collections;
using System.IO.Compression;
using MessagePack;
using MessagePack.Resolvers;
using PrivateServer.Codec;

namespace PrivateServer.State;

/// <summary>
/// Scans the official client's BestHTTP LocalCache/Content folder on startup and
/// imports cached episode `.bin` scripts (and `master_data.bin` when missing or newer).
/// </summary>
public static class BestHttpCacheSync
{
    private static readonly MessagePackSerializerOptions MsgPackOptions =
        MessagePackSerializerOptions.Standard.WithResolver(ContractlessStandardResolver.Instance);

    private static readonly MessagePackSerializerOptions CompressedMsgPackOptions =
        ApiEnvelope.CompressedOptions;

    public sealed record SyncSummary(int ScenesImported, int ScenesSkipped, bool MasterDataImported);

    public static string? GetDefaultBestHttpContentDir()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            return null;
        }

        DirectoryInfo? parent = Directory.GetParent(localAppData);
        if (parent is null)
        {
            return null;
        }

        return Path.Combine(
            parent.FullName,
            "LocalLow",
            "KMS",
            "マブラヴ・ガールズガーデン",
            "com.Tivadar.Best.HTTP.v3",
            "LocalCache",
            "Content");
    }

    public static SyncSummary Sync(
        string? bestHttpContentDir,
        string episodeScenesDir,
        string? masterDataDestPath,
        ILogger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(bestHttpContentDir) || !Directory.Exists(bestHttpContentDir))
        {
            return new SyncSummary(0, 0, false);
        }

        int scanned = 0;
        int imported = 0;
        int skipped = 0;
        int masterCandidates = 0;
        bool trackMaster = !string.IsNullOrWhiteSpace(masterDataDestPath);
        string? newestMasterCandidate = null;
        DateTime newestMasterTime = DateTime.MinValue;
        long newestMasterLength = -1;

        foreach (string cacheFile in Directory.EnumerateFiles(bestHttpContentDir, "content.cache", SearchOption.AllDirectories))
        {
            scanned++;
            byte[] raw;
            try
            {
                raw = File.ReadAllBytes(cacheFile);
            }
            catch (IOException)
            {
                continue;
            }

            long? sceneId = TryExtractSceneId(raw);
            if (sceneId.HasValue)
            {
                Directory.CreateDirectory(episodeScenesDir);
                string dest = Path.Combine(episodeScenesDir, $"{sceneId.Value}.bin");
                if (File.Exists(dest))
                {
                    skipped++;
                    continue;
                }

                WriteAtomic(dest, raw);
                imported++;
                continue;
            }

            if (trackMaster && IsMasterData(raw))
            {
                masterCandidates++;
                DateTime mtime = File.GetLastWriteTimeUtc(cacheFile);
                if (mtime > newestMasterTime || (mtime == newestMasterTime && raw.LongLength > newestMasterLength))
                {
                    newestMasterTime = mtime;
                    newestMasterLength = raw.LongLength;
                    newestMasterCandidate = cacheFile;
                }
            }
        }

        bool masterImported = false;
        if (trackMaster && newestMasterCandidate is not null && masterDataDestPath is not null)
        {
            bool shouldImport = !File.Exists(masterDataDestPath);
            if (!shouldImport)
            {
                DateTime existingTime = File.GetLastWriteTimeUtc(masterDataDestPath);
                shouldImport = newestMasterTime > existingTime;
            }

            if (shouldImport)
            {
                byte[] candidateBytes = File.ReadAllBytes(newestMasterCandidate);
                if (!File.Exists(masterDataDestPath) || !candidateBytes.AsSpan().SequenceEqual(File.ReadAllBytes(masterDataDestPath)))
                {
                    string? masterDir = Path.GetDirectoryName(masterDataDestPath);
                    if (!string.IsNullOrEmpty(masterDir))
                    {
                        Directory.CreateDirectory(masterDir);
                    }

                    WriteAtomic(masterDataDestPath, candidateBytes, overwrite: true);
                    masterImported = true;
                }
            }
        }

        logger?.LogInformation(
            "[BestHttpCacheSync] Scanned {Scanned} cache file(s), {MasterCandidates} master candidate(s); imported {ScenesImported} episode scene(s) (skipped {ScenesSkipped} existing), master_data.bin imported={MasterImported}",
            scanned,
            masterCandidates,
            imported,
            skipped,
            masterImported);

        return new SyncSummary(imported, skipped, masterImported);
    }

    public const int MaxSceneBinBytes = 10 * 1024 * 1024;

    public static bool TryValidateSceneBin(byte[] raw, long expectedSceneId, out string reason)
    {
        if (raw.Length == 0)
        {
            reason = "empty payload";
            return false;
        }

        if (raw.Length > MaxSceneBinBytes)
        {
            reason = $"payload exceeds {MaxSceneBinBytes} bytes";
            return false;
        }

        byte[] payload = raw;
        if (raw.Length >= 2 && raw[0] == 0x1F && raw[1] == 0x8B)
        {
            try
            {
                using var input = new MemoryStream(raw);
                using var gzip = new GZipStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream();
                byte[] buffer = new byte[16384];
                int total = 0;
                int read;
                while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0)
                {
                    total += read;
                    if (total > MaxSceneBinBytes)
                    {
                        reason = $"decompressed payload exceeds {MaxSceneBinBytes} bytes";
                        return false;
                    }
                    output.Write(buffer, 0, read);
                }
                payload = output.ToArray();
            }
            catch (InvalidDataException)
            {
                reason = "corrupt gzip stream";
                return false;
            }
        }

        long? extractedId = TryExtractSceneId(payload);
        if (extractedId is null)
        {
            reason = "not a valid SceneFrameMaster[] MessagePack payload";
            return false;
        }

        if (extractedId.Value != expectedSceneId)
        {
            reason = $"sceneId mismatch (expected {expectedSceneId}, got {extractedId.Value})";
            return false;
        }

        if (IsEmptyOrStubPayload(payload, out int totalFrames, out int nonEmptyFrames))
        {
            reason = $"empty/stripped scene payload ({nonEmptyFrames}/{totalFrames} non-empty frames)";
            return false;
        }

        reason = string.Empty;
        return true;
    }

    public static bool IsSceneBinEmptyOrStub(string filePath)
    {
        try
        {
            if (!File.Exists(filePath))
            {
                return true;
            }

            byte[] raw = File.ReadAllBytes(filePath);
            if (raw.Length == 0)
            {
                return true;
            }

            byte[] payload = raw;
            if (raw.Length >= 2 && raw[0] == 0x1F && raw[1] == 0x8B)
            {
                using var input = new MemoryStream(raw);
                using var gzip = new GZipStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream();
                gzip.CopyTo(output);
                payload = output.ToArray();
            }

            return IsEmptyOrStubPayload(payload, out _, out _);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsEmptyOrStubPayload(byte[] payload, out int totalFrames, out int nonEmptyFrames)
    {
        totalFrames = 0;
        nonEmptyFrames = 0;

        object? decoded;
        try
        {
            decoded = MessagePackSerializer.Deserialize<object?>(payload, CompressedMsgPackOptions);
        }
        catch
        {
            return false;
        }

        if (decoded is not IList outer)
        {
            return false;
        }

        totalFrames = outer.Count;
        foreach (object? item in outer)
        {
            if (item is IList frame && frame.Count > 4 && frame[4] is not null)
            {
                string? s = frame[4] as string ?? Convert.ToString(frame[4]);
                if (!string.IsNullOrWhiteSpace(s))
                {
                    nonEmptyFrames++;
                }
            }
        }

        // Catch stripped/blank scripts like Chapter 10 / Epilogue (20-284 frames with 0-4 non-empty JSON entries).
        return totalFrames > 5 && nonEmptyFrames <= 5;
    }

    public static long? TryExtractSceneId(byte[] raw)
    {
        if (raw.Length == 0)
        {
            return null;
        }

        object? decoded;
        try
        {
            decoded = MessagePackSerializer.Deserialize<object?>(raw, CompressedMsgPackOptions);
        }
        catch
        {
            return null;
        }

        if (decoded is not IList outer || outer.Count == 0 || outer.Count == 2)
        {
            return null;
        }

        if (outer[0] is not IList first || first.Count < 5)
        {
            return null;
        }

        if (!TryAsInt64(first[0], out long frameNo) || frameNo < 1)
        {
            return null;
        }

        if (!TryAsInt64(first[1], out long sceneId) || sceneId < 10_000_000)
        {
            return null;
        }

        if (first[4] is not string cfg || !cfg.AsSpan().TrimStart().StartsWith("{"))
        {
            return null;
        }

        return sceneId;
    }

    public static bool IsMasterData(byte[] raw)
    {
        if (raw.Length >= 500_000 && (raw[0] != 0x1F || raw[1] != 0x8B))
        {
            return IsDecodedMasterList(raw);
        }

        return IsGzippedMasterData(raw);
    }

    public static bool IsGzippedMasterData(byte[] raw)
    {
        if (raw.Length < 1_000 || raw[0] != 0x1F || raw[1] != 0x8B)
        {
            return false;
        }

        try
        {
            using var input = new MemoryStream(raw);
            using var gz = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            gz.CopyTo(output);
            byte[] decompressed = output.ToArray();
            if (decompressed.Length < 500_000)
            {
                return false;
            }

            return IsDecodedMasterList(decompressed);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsDecodedMasterList(byte[] payload)
    {
        try
        {
            object? decoded = MessagePackSerializer.Deserialize<object?>(payload, CompressedMsgPackOptions);
            return decoded is IList outer && outer.Count >= 2;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryAsInt64(object? value, out long result)
    {
        switch (value)
        {
            case sbyte v:
                result = v;
                return true;
            case byte v:
                result = v;
                return true;
            case short v:
                result = v;
                return true;
            case ushort v:
                result = v;
                return true;
            case int v:
                result = v;
                return true;
            case uint v:
                result = v;
                return true;
            case long v:
                result = v;
                return true;
            default:
                result = 0;
                return false;
        }
    }

    private static void WriteAtomic(string destPath, byte[] bytes, bool overwrite = false)
    {
        string tmpPath = destPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(tmpPath, bytes);
        File.Move(tmpPath, destPath, overwrite: overwrite);
    }
}
