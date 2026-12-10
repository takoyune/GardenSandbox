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
}
