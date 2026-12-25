using System.Net;
using PrivateServer.State;

namespace PrivateServer.Tests;

public sealed class UpdateCheckerTests
{
    [Theory]
    [InlineData("1.1.2", "v1.1.3", true)]
    [InlineData("v1.1.2", "v1.1.10", true)]
    [InlineData("1.1.2", "v1.2.0", true)]
    [InlineData("1.1.2", "v2.0.0", true)]
    [InlineData("1.1.2", "v1.1.2", false)]
    [InlineData("1.1.3", "v1.1.2", false)]
    [InlineData("1.1.2+abc123", "v1.1.3", true)]
    [InlineData("1.1.2", "not-a-version", false)]
    public void IsNewerVersion_ComparesSemVerCorrectly(string current, string latest, bool expected)
    {
        Assert.Equal(expected, UpdateChecker.IsNewerVersion(current, latest));
    }

    [Fact]
    public void ExtractTagFromLocation_ParsesRedirectPath()
    {
        Assert.Equal("v1.2.0", UpdateChecker.ExtractTagFromLocation(new Uri("https://github.com/takoyune/GardenSandbox/releases/tag/v1.2.0")));
        Assert.Equal("v1.2.0", UpdateChecker.ExtractTagFromLocation(new Uri("https://github.com/takoyune/GardenSandbox/releases/tag/v1.2.0?ref=test")));
        Assert.Null(UpdateChecker.ExtractTagFromLocation(new Uri("https://github.com/takoyune/GardenSandbox/releases")));
        Assert.Null(UpdateChecker.ExtractTagFromLocation(null));
    }

    [Fact]
    public async Task CheckAsync_DetectsNewerVersionFromRedirect()
    {
        using var client = new HttpClient(new StubHandler(_ =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.Found);
            resp.Headers.Location = new Uri("https://github.com/takoyune/GardenSandbox/releases/tag/v1.2.0");
            return resp;
        }));

        UpdateChecker.UpdateCheckResult res = await UpdateChecker.CheckAsync("1.1.2", client);
        Assert.True(res.UpdateAvailable);
        Assert.Equal("v1.1.2", res.CurrentVersion);
        Assert.Equal("v1.2.0", res.LatestVersion);
    }

    [Fact]
    public async Task CheckAsync_ReturnsFalseWhenOfflineOrError()
    {
        using var client = new HttpClient(new StubHandler(_ => throw new HttpRequestException("offline")));

        UpdateChecker.UpdateCheckResult res = await UpdateChecker.CheckAsync("1.1.2", client);
        Assert.False(res.UpdateAvailable);
        Assert.Null(res.LatestVersion);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(handler(request));
    }
}
