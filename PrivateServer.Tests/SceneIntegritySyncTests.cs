using System.Net;
using System.Text;
using PrivateServer.State;
using Xunit;

namespace PrivateServer.Tests;

public sealed class SceneIntegritySyncTests
{
    private sealed class FakeHandler(Func<Uri, HttpResponseMessage> handler) : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(handler(request.RequestUri!));
        }
    }

    [Fact]
    public void ParseManifest_AndDeriveUrl_WorkCleanly()
    {
        string hash = SceneIntegritySync.ComputeSha256Hex(Encoding.UTF8.GetBytes("real"));
        var manifest = SceneIntegritySync.ParseManifest($"# comment\n10350101 {hash} 4\nbadline\n");

        Assert.Single(manifest);
        Assert.Equal(hash, manifest["10350101"].Sha256Hex);
        Assert.Equal(4L, manifest["10350101"].SizeBytes);
        Assert.Equal(
            "https://raw.githubusercontent.com/takoyune/GardenSandbox-Scenes/main/scenes_sha256.txt",
            SceneIntegritySync.DeriveManifestUrl("https://raw.githubusercontent.com/takoyune/GardenSandbox-Scenes/main/scenes/"));
    }

    [Fact]
    public async Task VerifyAndRepairAsync_ReplacesMismatchedFile_AndSkipsValidFile()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "gs_integrity_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            byte[] goodBytes = Encoding.UTF8.GetBytes("good-scene-10000101");
            byte[] realBytes = Encoding.UTF8.GetBytes("real-scene-10350101-fixed");
            byte[] fillerBytes = Encoding.UTF8.GetBytes("old-filler");

            await File.WriteAllBytesAsync(Path.Combine(tempDir, "10000101.bin"), goodBytes);
            await File.WriteAllBytesAsync(Path.Combine(tempDir, "10350101.bin"), fillerBytes);

            string goodHash = SceneIntegritySync.ComputeSha256Hex(goodBytes);
            string realHash = SceneIntegritySync.ComputeSha256Hex(realBytes);
            string manifest = $"10000101 {goodHash} {goodBytes.Length}\n10350101 {realHash} {realBytes.Length}\n";

            var handler = new FakeHandler(uri =>
            {
                if (uri.AbsolutePath.EndsWith("scenes_sha256.txt"))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(manifest) };
                }

                if (uri.AbsolutePath.EndsWith("10350101.bin"))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(realBytes) };
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            using var http = new HttpClient(handler);
            SceneIntegritySync.SyncReport report = await SceneIntegritySync.VerifyAndRepairAsync(
                tempDir,
                "https://example.test/scenes_sha256.txt",
                "https://example.test/scenes/",
                http);

            Assert.Equal(2, report.Checked);
            Assert.Equal(1, report.Replaced);
            Assert.Equal(0, report.Failed);
            Assert.Equal(2, handler.CallCount); // 1 manifest + 1 bad file only
            Assert.Equal(realBytes, await File.ReadAllBytesAsync(Path.Combine(tempDir, "10350101.bin")));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task VerifyAndRepairAsync_DoesNotOverwrite_WhenDownloadedHashDoesNotMatch()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "gs_integrity_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            byte[] oldBytes = Encoding.UTF8.GetBytes("old");
            byte[] expectedBytes = Encoding.UTF8.GetBytes("expected");
            byte[] badDownload = Encoding.UTF8.GetBytes("corrupt");

            await File.WriteAllBytesAsync(Path.Combine(tempDir, "10350101.bin"), oldBytes);
            string expectedHash = SceneIntegritySync.ComputeSha256Hex(expectedBytes);
            string manifest = $"10350101 {expectedHash} {expectedBytes.Length}\n";

            var handler = new FakeHandler(uri =>
                uri.AbsolutePath.EndsWith("scenes_sha256.txt")
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(manifest) }
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(badDownload) });

            using var http = new HttpClient(handler);
            SceneIntegritySync.SyncReport report = await SceneIntegritySync.VerifyAndRepairAsync(
                tempDir,
                "https://example.test/scenes_sha256.txt",
                "https://example.test/scenes/",
                http);

            Assert.Equal(0, report.Replaced);
            Assert.Equal(1, report.Failed);
            Assert.Equal(oldBytes, await File.ReadAllBytesAsync(Path.Combine(tempDir, "10350101.bin")));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
