using System.Net;
using System.Text;
using MessagePack;
using MessagePack.Resolvers;
using PrivateServer.Codec;
using PrivateServer.State;

namespace PrivateServer.Tests;

public sealed class AccountSceneSyncTests : IDisposable
{
    private readonly string _tempDir;

    public AccountSceneSyncTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "GardenSandboxSyncTests_" + Guid.NewGuid().ToString("N"));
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
    public async Task RunAsync_WhenUserDeclinesConsent_DoesNotReadTokenOrCallNetwork()
    {
        bool tokenCalled = false;
        var input = new StringReader("n\n");
        var output = new StringWriter();

        AccountSceneSync.SyncReport report = await AccountSceneSync.RunAsync(
            Path.Combine(_tempDir, "master_data.bin"),
            Path.Combine(_tempDir, "scenes"),
            Path.Combine(_tempDir, "upload"),
            () => { tokenCalled = true; return "secret"; },
            autoConsent: false,
            input: input,
            output: output);

        Assert.False(report.Consented);
        Assert.False(tokenCalled);
    }

    [Fact]
    public async Task RunAsync_DownloadsOwnedScenes_AndExportsMissingFromCommunityRepo()
    {
        string masterPath = TestHelpers.WriteMasterDataFile(
            Path.Combine(_tempDir, "master_data.bin"),
            new object?[][]
            {
                new object?[] { 13, new object?[] { 40000201L, 400002L, 1, 1, false, "Test Scene 1" } },
                new object?[] { 13, new object?[] { 50001102L, 500011L, 2, 2, true, "Test Scene 2" } },
            },
            "test_v1");
        string scenesDir = Path.Combine(_tempDir, "cache", "episode_scenes");
        Directory.CreateDirectory(Path.GetDirectoryName(scenesDir)!);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(scenesDir)!, "device_id.txt"), "real-device-id-123");
        string uploadDir = Path.Combine(_tempDir, "scenes_to_upload");
        byte[] expectedBin = MessagePackSerializer.Serialize(
            new object?[] { new object?[] { 1, 40000201L, null, null, "{\"Phrase\":{\"Text\":\"hi\"}}" } },
            ApiEnvelope.UncompressedOptions);

        var handler = new MockHandler(req =>
        {
            string url = req.RequestUri!.ToString();
            if (url.EndsWith("/api/Account/erolabs/auth", StringComparison.Ordinal))
            {
                return MsgPackOkResponse(new object?[] { new object?[] { 1, "auth-tok", false }, false, true, 2L, "U1", true, 50 });
            }
            if (url.EndsWith("/api/worlds/2/login", StringComparison.Ordinal))
            {
                return MsgPackOkResponse(new object?[] { 1, "sess-tok", false });
            }
            if (url.EndsWith("/api/episode/scenes/40000201/dataSource", StringComparison.Ordinal))
            {
                return MsgPackOkResponse(new object?[] { "en/master-data/scenes/40000201.bin?sv=test" });
            }
            if (url.EndsWith("/api/episode/scenes/50001102/dataSource", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest);
            }
            if (url.Contains("en/master-data/scenes/40000201.bin", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(expectedBin) };
            }
            if (req.Method == HttpMethod.Head && url.EndsWith("/40000201.bin", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        AccountSceneSync.SyncReport report = await AccountSceneSync.RunAsync(
            masterPath,
            scenesDir,
            uploadDir,
            () => "registry-access-token",
            handler: handler,
            autoConsent: true,
            output: new StringWriter(),
            backendUrl: "https://api.example",
            privateCdnUrl: "https://cdn.example/",
            communityScenesUrl: "https://community.example/scenes/");

        Assert.True(report.Consented);
        Assert.Equal(2, report.TotalScenes);
        Assert.Equal(1, report.Downloaded);
        Assert.Equal(1, report.Unavailable);
        Assert.Equal(1, report.ExportedForUpload);
        Assert.Equal(expectedBin, File.ReadAllBytes(Path.Combine(scenesDir, "40000201.bin")));
        Assert.Equal(expectedBin, File.ReadAllBytes(Path.Combine(uploadDir, "40000201.bin")));
    }

    [Fact]
    public async Task RunAsync_WhenSceneTimesOut_ContinuesAndReportsUnavailable()
    {
        string masterPath = TestHelpers.WriteMasterDataFile(
            Path.Combine(_tempDir, "master_data.bin"),
            new object?[][]
            {
                new object?[] { 13, new object?[] { 40000201L, 400002L, 1, 1, false, "S1" } },
                new object?[] { 13, new object?[] { 40000202L, 400002L, 2, 2, true, "S2" } },
            },
            "test_v1");
        string scenesDir = Path.Combine(_tempDir, "cache", "episode_scenes");
        Directory.CreateDirectory(Path.GetDirectoryName(scenesDir)!);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(scenesDir)!, "device_id.txt"), "real-device-id-123");
        byte[] validBin = MessagePackSerializer.Serialize(
            new object?[] { new object?[] { 1, 40000202L, null, null, "{\"Phrase\":{\"Text\":\"ok\"}}" } },
            ApiEnvelope.UncompressedOptions);

        var handler = new MockHandler(req =>
        {
            string url = req.RequestUri!.ToString();
            if (url.EndsWith("/api/Account/erolabs/auth", StringComparison.Ordinal))
                return MsgPackOkResponse(new object?[] { new object?[] { 1, "auth-tok", false }, false, true, 2L, "U1", true, 50 });
            if (url.EndsWith("/api/worlds/2/login", StringComparison.Ordinal))
                return MsgPackOkResponse(new object?[] { 1, "sess-tok", false });
            if (url.EndsWith("/api/episode/scenes/40000201/dataSource", StringComparison.Ordinal))
                throw new TaskCanceledException("simulated timeout");
            if (url.EndsWith("/api/episode/scenes/40000202/dataSource", StringComparison.Ordinal))
                return MsgPackOkResponse(new object?[] { "en/scenes/40000202.bin" });
            if (url.Contains("en/scenes/40000202.bin", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(validBin) };
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        AccountSceneSync.SyncReport report = await AccountSceneSync.RunAsync(
            masterPath, scenesDir, Path.Combine(_tempDir, "upload"), () => "tok",
            handler: handler, autoConsent: true, output: new StringWriter(),
            backendUrl: "https://api.example", privateCdnUrl: "https://cdn.example/", communityScenesUrl: null);

        Assert.Equal(1, report.Downloaded);
        Assert.Equal(1, report.Unavailable);
    }

    [Fact]
    public async Task RunAsync_WhenSceneBodyInvalid_DoesNotCacheOrExport()
    {
        string masterPath = TestHelpers.WriteMasterDataFile(
            Path.Combine(_tempDir, "master_data.bin"),
            new object?[][] { new object?[] { 13, new object?[] { 40000201L, 400002L, 1, 1, false, "S1" } } },
            "test_v1");
        string scenesDir = Path.Combine(_tempDir, "cache", "episode_scenes");
        Directory.CreateDirectory(Path.GetDirectoryName(scenesDir)!);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(scenesDir)!, "device_id.txt"), "real-device-id-123");
        string uploadDir = Path.Combine(_tempDir, "upload");

        var handler = new MockHandler(req =>
        {
            string url = req.RequestUri!.ToString();
            if (url.EndsWith("/api/Account/erolabs/auth", StringComparison.Ordinal))
                return MsgPackOkResponse(new object?[] { new object?[] { 1, "auth-tok", false }, false, true, 2L, "U1", true, 50 });
            if (url.EndsWith("/api/worlds/2/login", StringComparison.Ordinal))
                return MsgPackOkResponse(new object?[] { 1, "sess-tok", false });
            if (url.EndsWith("/api/episode/scenes/40000201/dataSource", StringComparison.Ordinal))
                return MsgPackOkResponse(new object?[] { "en/scenes/40000201.bin" });
            if (url.Contains("en/scenes/40000201.bin", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>error</html>") };
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        AccountSceneSync.SyncReport report = await AccountSceneSync.RunAsync(
            masterPath, scenesDir, uploadDir, () => "tok",
            handler: handler, autoConsent: true, output: new StringWriter(),
            backendUrl: "https://api.example", privateCdnUrl: "https://cdn.example/", communityScenesUrl: "https://community.example/");

        Assert.Equal(0, report.Downloaded);
        Assert.Equal(1, report.Unavailable);
        Assert.False(File.Exists(Path.Combine(scenesDir, "40000201.bin")));
        Assert.False(File.Exists(Path.Combine(uploadDir, "40000201.bin")));
    }

    [Fact]
    public async Task RunAsync_WhenDeviceIdMissing_ReturnsZeroDownloadsWithoutHttpCalls()
    {
        string masterPath = TestHelpers.WriteMasterDataFile(
            Path.Combine(_tempDir, "master_data.bin"),
            new object?[][] { new object?[] { 13, new object?[] { 40000201L, 400002L, 1, 1, false, "S1" } } },
            "test_v1");
        int httpCalls = 0;
        var handler = new MockHandler(_ => { httpCalls++; return new HttpResponseMessage(HttpStatusCode.OK); });

        AccountSceneSync.SyncReport report = await AccountSceneSync.RunAsync(
            masterPath,
            Path.Combine(_tempDir, "cache", "episode_scenes"),
            Path.Combine(_tempDir, "upload"),
            () => "tok",
            handler: handler,
            autoConsent: true,
            output: new StringWriter(),
            backendUrl: "https://api.example",
            privateCdnUrl: "https://cdn.example/");

        Assert.Equal(0, report.Downloaded);
        Assert.Equal(0, httpCalls);
    }

    [Fact]
    public void TryValidateSceneBin_RejectsStrippedEmptyScenePayload()
    {
        var frames = Enumerable.Range(1, 20)
            .Select(i => (object?)new object?[] { i, 10310101L, null, null, i == 1 ? "{\"Phrase\":{\"TitleAssetId\":\"title\"}}" : "" })
            .ToArray();
        byte[] stripped = MessagePack.MessagePackSerializer.Serialize(frames, ApiEnvelope.CompressedOptions);

        bool ok = BestHttpCacheSync.TryValidateSceneBin(stripped, 10310101L, out string reason);
        Assert.False(ok);
        Assert.Contains("empty/stripped", reason, StringComparison.OrdinalIgnoreCase);

        string stubPath = Path.Combine(_tempDir, "10310101.bin");
        File.WriteAllBytes(stubPath, stripped);
        Assert.True(BestHttpCacheSync.IsSceneBinEmptyOrStub(stubPath));
    }

    [Fact]
    public void TryValidateSceneBin_AcceptsPopulatedScenePayload()
    {
        var frames = Enumerable.Range(1, 10)
            .Select(i => (object?)new object?[] { i, 10270301L, null, null, $"{{\"Phrase\":{{\"Text\":\"Line {i}\"}}}}" })
            .ToArray();
        byte[] valid = MessagePack.MessagePackSerializer.Serialize(frames, ApiEnvelope.CompressedOptions);

        bool ok = BestHttpCacheSync.TryValidateSceneBin(valid, 10270301L, out string reason);
        Assert.True(ok, reason);

        string validPath = Path.Combine(_tempDir, "10270301.bin");
        File.WriteAllBytes(validPath, valid);
        Assert.False(BestHttpCacheSync.IsSceneBinEmptyOrStub(validPath));
    }

    private static HttpResponseMessage MsgPackOkResponse(object? result)
    {
        byte[] bytes = ApiEnvelope.Encode(ApiResponse<object?>.Ok(result));
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(bytes),
        };
    }

    private sealed class MockHandler(Func<HttpRequestMessage, HttpResponseMessage> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(fn(request));
    }
}
