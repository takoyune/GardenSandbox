using System.IO.Compression;
using MessagePack;
using MessagePack.Resolvers;
using PrivateServer.State;

namespace PrivateServer.Tests;

public sealed class BestHttpCacheSyncTests : IDisposable
{
    private readonly string _tempDir;

    public BestHttpCacheSyncTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "GardenOfflineTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void Sync_ExtractsEpisodeBin_AndSkipsExistingOrNonEpisode()
    {
        string bestHttpDir = Path.Combine(_tempDir, "BestHttpContent");
        string scenesDir = Path.Combine(_tempDir, "episode_scenes");
        Directory.CreateDirectory(Path.Combine(bestHttpDir, "aaa"));
        Directory.CreateDirectory(Path.Combine(bestHttpDir, "bbb"));
        Directory.CreateDirectory(Path.Combine(bestHttpDir, "ccc"));
        Directory.CreateDirectory(scenesDir);

        byte[] scene1 = SerializeMsgPack(new object?[]
        {
            new object?[] { 1, 10000101L, null, null, "{\"Phrase\":{\"Text\":\"Hello\"}}" },
        });
        byte[] existingScene = SerializeMsgPack(new object?[]
        {
            new object?[] { 1, 10000201L, null, null, "{\"Phrase\":{\"Text\":\"New\"}}" },
        });
        byte[] nonScene = SerializeMsgPack(new object?[] { 1, "not-a-scene" });

        File.WriteAllBytes(Path.Combine(bestHttpDir, "aaa", "content.cache"), scene1);
        File.WriteAllBytes(Path.Combine(bestHttpDir, "bbb", "content.cache"), existingScene);
        File.WriteAllBytes(Path.Combine(bestHttpDir, "ccc", "content.cache"), nonScene);
        File.WriteAllBytes(Path.Combine(scenesDir, "10000201.bin"), new byte[] { 1, 2, 3 });

        BestHttpCacheSync.SyncSummary summary = BestHttpCacheSync.Sync(
            bestHttpDir,
            scenesDir,
            masterDataDestPath: null);

        Assert.Equal(1, summary.ScenesImported);
        Assert.Equal(1, summary.ScenesSkipped);
        Assert.False(summary.MasterDataImported);
        Assert.Equal(scene1, File.ReadAllBytes(Path.Combine(scenesDir, "10000101.bin")));
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(Path.Combine(scenesDir, "10000201.bin")));
    }

    [Fact]
    public void Sync_ExtractsMasterData_WhenMissing_AndDoesNotOverwriteExisting()
    {
        string bestHttpDir = Path.Combine(_tempDir, "BestHttpContent");
        string scenesDir = Path.Combine(_tempDir, "episode_scenes");
        string masterDest = Path.Combine(_tempDir, "master_data.bin");
        Directory.CreateDirectory(Path.Combine(bestHttpDir, "m1"));

        byte[] innerPayload = SerializeMsgPack(new object?[]
        {
            new byte[] { 1, 2, 3, 4 },
            new byte[600_000],
        });
        byte[] gzippedMaster = GzipCompress(innerPayload);
        File.WriteAllBytes(Path.Combine(bestHttpDir, "m1", "content.cache"), gzippedMaster);

        BestHttpCacheSync.SyncSummary first = BestHttpCacheSync.Sync(bestHttpDir, scenesDir, masterDest);
        Assert.True(first.MasterDataImported);
        Assert.True(File.Exists(masterDest));
        Assert.Equal(gzippedMaster, File.ReadAllBytes(masterDest));

        File.WriteAllBytes(masterDest, new byte[] { 9, 9, 9 });
        BestHttpCacheSync.SyncSummary second = BestHttpCacheSync.Sync(bestHttpDir, scenesDir, masterDest);
        Assert.False(second.MasterDataImported);
        Assert.Equal(new byte[] { 9, 9, 9 }, File.ReadAllBytes(masterDest));
    }

    [Fact]
    public void Sync_MissingDirectory_ReturnsZeroWithoutThrowing()
    {
        string missingDir = Path.Combine(_tempDir, "does-not-exist");
        string scenesDir = Path.Combine(_tempDir, "episode_scenes");

        BestHttpCacheSync.SyncSummary summary = BestHttpCacheSync.Sync(missingDir, scenesDir, null);

        Assert.Equal(0, summary.ScenesImported);
        Assert.Equal(0, summary.ScenesSkipped);
        Assert.False(summary.MasterDataImported);
    }

    [Fact]
    public void Sync_ReplacesExistingMasterData_WhenCacheHasNewerCopy()
    {
        string bestHttpDir = Path.Combine(_tempDir, "BestHttpContent");
        string scenesDir = Path.Combine(_tempDir, "episode_scenes");
        string masterDest = Path.Combine(_tempDir, "master_data.bin");
        Directory.CreateDirectory(Path.Combine(bestHttpDir, "m_new"));

        byte[] oldMaster = SerializeMsgPack(new object?[] { new byte[600_000], "old" });
        File.WriteAllBytes(masterDest, oldMaster);
        File.SetLastWriteTimeUtc(masterDest, DateTime.UtcNow.AddHours(-2));

        byte[] newMaster = SerializeMsgPack(new object?[] { new byte[600_000], "new" });
        string cacheFile = Path.Combine(bestHttpDir, "m_new", "content.cache");
        File.WriteAllBytes(cacheFile, newMaster);
        File.SetLastWriteTimeUtc(cacheFile, DateTime.UtcNow.AddHours(-1));

        BestHttpCacheSync.SyncSummary updated = BestHttpCacheSync.Sync(bestHttpDir, scenesDir, masterDest);
        Assert.True(updated.MasterDataImported);
        Assert.Equal(newMaster, File.ReadAllBytes(masterDest));

        // Same content even with a newer timestamp should not rewrite.
        File.SetLastWriteTimeUtc(cacheFile, DateTime.UtcNow.AddMinutes(5));
        BestHttpCacheSync.SyncSummary unchanged = BestHttpCacheSync.Sync(bestHttpDir, scenesDir, masterDest);
        Assert.False(unchanged.MasterDataImported);
    }

    [Fact]
    public void Sync_ExtractsRawMsgPackMasterData_WhenNotGzipped()
    {
        string bestHttpDir = Path.Combine(_tempDir, "BestHttpContent");
        string scenesDir = Path.Combine(_tempDir, "episode_scenes");
        string masterDest = Path.Combine(_tempDir, "master_data.bin");
        Directory.CreateDirectory(Path.Combine(bestHttpDir, "m_raw"));

        byte[] rawMaster = SerializeMsgPack(new object?[]
        {
            new byte[600_000],
            "1796132288_1796155199",
        });
        File.WriteAllBytes(Path.Combine(bestHttpDir, "m_raw", "content.cache"), rawMaster);

        BestHttpCacheSync.SyncSummary summary = BestHttpCacheSync.Sync(bestHttpDir, scenesDir, masterDest);
        Assert.True(summary.MasterDataImported);
        Assert.Equal(rawMaster, File.ReadAllBytes(masterDest));
    }

    [Fact]
    public void TryValidateSceneBin_AcceptsGzippedLz4BlockArrayScene()
    {
        byte[] lz4Scene = MessagePackSerializer.Serialize(
            new object?[]
            {
                new object?[] { 1, 40009502L, null, null, "{\"Phrase\":{\"Text\":\"Olga & Nadja\"}}" },
            },
            PrivateServer.Codec.ApiEnvelope.CompressedOptions);
        byte[] gzScene = GzipCompress(lz4Scene);

        bool ok = BestHttpCacheSync.TryValidateSceneBin(gzScene, 40009502L, out string reason);
        Assert.True(ok, reason);
        Assert.False(BestHttpCacheSync.TryValidateSceneBin(gzScene, 40009501L, out _));
    }

    private static byte[] SerializeMsgPack(object? value) =>
        MessagePackSerializer.Serialize(
            value,
            MessagePackSerializerOptions.Standard.WithResolver(ContractlessStandardResolver.Instance));

    private static byte[] GzipCompress(byte[] raw)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true))
        {
            gz.Write(raw, 0, raw.Length);
        }

        return ms.ToArray();
    }
}
