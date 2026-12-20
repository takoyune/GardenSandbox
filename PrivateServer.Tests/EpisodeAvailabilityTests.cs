using System.IO.Compression;
using MessagePack;
using PrivateServer.Codec;
using PrivateServer.State;

namespace PrivateServer.Tests;

public sealed class EpisodeAvailabilityTests
{
    [Fact]
    public void ParseMissingScenesMarkdown_ExtractsMissingSceneIds()
    {
        string md = """
            # Missing Episode Scene .bin Files
            | File | Episode ID | Memory / Group | Episode Title | Part | How to Get |
            |---|---:|---|---|---:|---|
            | 40000401.bin | 400004 | Nanairo | A New World | 1 | Obtain |
            | 40000402.bin | 400004 | Nanairo | A New World | 2 (18+) | Obtain |
            | 50000101.bin | 500001 | Special | Test | 1 | Obtain |
            """;

        HashSet<long> missing = EpisodeAvailability.ParseMissingScenesMarkdown(md);

        Assert.Equal(3, missing.Count);
        Assert.Contains(40000401L, missing);
        Assert.Contains(40000402L, missing);
        Assert.Contains(50000101L, missing);
    }

    [Fact]
    public void ParseGitHubTreeSceneIds_ExtractsScenesBinIds()
    {
        string json = """
            {
              "tree": [
                { "path": "README.md", "type": "blob" },
                { "path": "scenes/40000101.bin", "type": "blob" },
                { "path": "scenes/40000102.bin", "type": "blob" },
                { "path": "scenes/50000902.bin", "type": "blob" }
              ]
            }
            """;

        HashSet<long> ids = EpisodeAvailability.ParseGitHubTreeSceneIds(json);

        Assert.Equal(3, ids.Count);
        Assert.Contains(40000101L, ids);
        Assert.Contains(40000102L, ids);
        Assert.Contains(50000902L, ids);
    }

    [Fact]
    public void AnnotateMasterDataBytes_PrefixesLocalGitHubAndMissingEpisodes()
    {
        object?[] masterRoot =
        {
            new object?[]
            {
                // EpisodeMaster (tag 8)
                new object?[] { 8, new object?[] { 400001L, null, "Meru", "Meru's Cooking" } },
                new object?[] { 8, new object?[] { 400002L, null, "Meru", "Private Tutor" } },
                new object?[] { 8, new object?[] { 400004L, null, "Nanairo", "A New World" } },
                new object?[] { 8, new object?[] { 100001L, null, "Main", "Prologue" } },
                // SceneMaster (tag 13)
                new object?[] { 13, new object?[] { 40000101L, 400001L } },
                new object?[] { 13, new object?[] { 40000102L, 400001L } },
                new object?[] { 13, new object?[] { 40000201L, 400002L } },
                new object?[] { 13, new object?[] { 40000202L, 400002L } },
                new object?[] { 13, new object?[] { 40000401L, 400004L } },
                new object?[] { 13, new object?[] { 40000402L, 400004L } },
            },
            "20261201",
        };

        byte[] uncompressed = MessagePackSerializer.Serialize(masterRoot, ApiEnvelope.CompressedOptions);
        using var gzMs = new MemoryStream();
        using (var gz = new GZipStream(gzMs, CompressionLevel.Fastest, leaveOpen: true))
        {
            gz.Write(uncompressed, 0, uncompressed.Length);
        }

        byte[] raw = gzMs.ToArray();
        var localIds = new HashSet<long> { 40000101L, 40000102L };
        var missingFromGitHub = new HashSet<long> { 40000401L, 40000402L };

        byte[] annotated = EpisodeAvailability.AnnotateMasterDataBytes(
            raw,
            localIds,
            gitHubSceneIds: null,
            missingFromGitHubIds: missingFromGitHub);

        MasterDataPackage decodedPkg = ApiEnvelope.DecodeMasterData(annotated);
        IReadOnlyList<object?> objects = decodedPkg.Objects;

        string TitleOf(long epId)
        {
            foreach (object? entry in objects)
            {
                if (entry is object?[] tagged &&
                    Convert.ToInt64(tagged[0]) == 8 &&
                    tagged[1] is object?[] row &&
                    Convert.ToInt64(row[0]) == epId)
                {
                    return Convert.ToString(row[3]) ?? string.Empty;
                }
            }

            throw new InvalidOperationException($"Episode {epId} not found");
        }

        Assert.Equal("[Local] Meru's Cooking", TitleOf(400001L));
        Assert.Equal("[GitHub] Private Tutor", TitleOf(400002L));
        Assert.Equal("[Missing] A New World", TitleOf(400004L));
        Assert.Equal("Prologue", TitleOf(100001L));
    }

    [Fact]
    public void AnnotateMasterDataBytes_ReordersOrderAndMemoryReceivedAtByAvailability()
    {
        object?[] masterRoot =
        {
            new object?[]
            {
                // EpisodeMaster (tag 8): [0:Id, 1:null, 2:Group, 3:Title, 4:Order, ..., 7:SpecialMemId, 8:null, 9:null, 10:MemId]
                new object?[] { 8, new object?[] { 400001L, null, "MemA", "MissingEp", 1L, null, null, null, null, null, 10001L } },
                new object?[] { 8, new object?[] { 400002L, null, "MemB", "GitHubEp", 2L, null, null, null, null, null, 10002L } },
                new object?[] { 8, new object?[] { 400003L, null, "MemC", "LocalEp", 3L, null, null, null, null, null, 10003L } },
                new object?[] { 8, new object?[] { 500003L, null, "SpA", "SpMissing", 1L, null, null, 10010L, null, null, null } },
                new object?[] { 8, new object?[] { 500004L, null, "SpB", "SpLocal", 2L, null, null, 10011L, null, null, null } },
                // SceneMaster (tag 13)
                new object?[] { 13, new object?[] { 40000101L, 400001L } },
                new object?[] { 13, new object?[] { 40000201L, 400002L } },
                new object?[] { 13, new object?[] { 40000301L, 400003L } },
                new object?[] { 13, new object?[] { 50000301L, 500003L } },
                new object?[] { 13, new object?[] { 50000401L, 500004L } },
            },
            "20261217",
        };

        byte[] raw = MessagePackSerializer.Serialize(masterRoot, ApiEnvelope.CompressedOptions);
        var localIds = new HashSet<long> { 40000301L, 50000401L };
        var missingFromGitHub = new HashSet<long> { 40000101L, 50000301L };

        byte[] annotated = EpisodeAvailability.AnnotateMasterDataBytes(
            raw,
            localIds,
            gitHubSceneIds: null,
            missingFromGitHubIds: missingFromGitHub);

        MasterDataPackage decodedPkg = ApiEnvelope.DecodeMasterData(annotated);
        long OrderOf(long epId)
        {
            foreach (object? entry in decodedPkg.Objects)
            {
                if (entry is object?[] tagged &&
                    Convert.ToInt64(tagged[0]) == 8 &&
                    tagged[1] is object?[] row &&
                    Convert.ToInt64(row[0]) == epId)
                {
                    return Convert.ToInt64(row[4]);
                }
            }

            throw new InvalidOperationException($"Episode {epId} not found");
        }

        // Order ascending: Local (0+) < GitHub (100_000+) < Missing (200_000+)
        Assert.Equal(3L, OrderOf(400003L));
        Assert.Equal(100_002L, OrderOf(400002L));
        Assert.Equal(200_001L, OrderOf(400001L));
        Assert.Equal(2L, OrderOf(500004L));
        Assert.Equal(200_001L, OrderOf(500003L));

        // ReceivedAt descending (Date Acquired default): Local > GitHub > Missing
        DateTimeOffset now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset localTs = EpisodeAvailability.GetMemoryReceivedAt(10003L, now);
        DateTimeOffset ghTs = EpisodeAvailability.GetMemoryReceivedAt(10002L, now);
        DateTimeOffset missingTs = EpisodeAvailability.GetMemoryReceivedAt(10001L, now);
        Assert.True(localTs > ghTs);
        Assert.True(ghTs > missingTs);
    }

    [Fact]
    public void ParseScenesIndexText_ExtractsSceneIds()
    {
        string text = "40000101\n40000102.bin\n\n50000902\r\nnot-a-scene\n";

        HashSet<long> ids = EpisodeAvailability.ParseScenesIndexText(text);

        Assert.Equal(3, ids.Count);
        Assert.Contains(40000101L, ids);
        Assert.Contains(40000102L, ids);
        Assert.Contains(50000902L, ids);
    }
}
