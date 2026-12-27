using System.Net;

namespace PrivateServer.State;

/// <summary>
/// Lightweight, rate-limit-free GitHub release checker that inspects the
/// HTTP redirect from <c>/releases/latest</c> instead of <c>api.github.com</c>.
/// </summary>
public static class UpdateChecker
{
    public const string DefaultLatestReleaseUrl = "https://github.com/takoyune/GardenSandbox/releases/latest";

    public sealed record UpdateCheckResult(
        bool UpdateAvailable,
        string CurrentVersion,
        string? LatestVersion,
        string ReleaseUrl);

    public static string? ExtractTagFromLocation(Uri? location)
    {
        if (location is null)
        {
            return null;
        }

        string path = location.IsAbsoluteUri ? location.AbsolutePath : location.OriginalString;
        const string marker = "/releases/tag/";
        int idx = path.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            return null;
        }

        string tag = path[(idx + marker.Length)..];
        int end = tag.IndexOfAny(['/', '?', '#']);
        if (end >= 0)
        {
            tag = tag[..end];
        }

        return string.IsNullOrWhiteSpace(tag) ? null : tag.Trim();
    }

    public static bool IsNewerVersion(string currentVersion, string latestTag)
    {
        if (!TryParseSemVer(currentVersion, out Version? current) ||
            !TryParseSemVer(latestTag, out Version? latest))
        {
            return false;
        }

        return latest > current;
    }

    public static bool TryParseSemVer(string raw, out Version? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string cleaned = raw.Trim();
        if (cleaned.StartsWith('v') || cleaned.StartsWith('V'))
        {
            cleaned = cleaned[1..];
        }

        int plusIdx = cleaned.IndexOf('+');
        if (plusIdx >= 0)
        {
            cleaned = cleaned[..plusIdx];
        }

        int dashIdx = cleaned.IndexOf('-');
        if (dashIdx >= 0)
        {
            cleaned = cleaned[..dashIdx];
        }

        if (!Version.TryParse(cleaned, out Version? parsed) || parsed is null)
        {
            return false;
        }

        version = new Version(
            parsed.Major,
            parsed.Minor,
            Math.Max(0, parsed.Build),
            Math.Max(0, parsed.Revision));
        return true;
    }

    public static async Task<UpdateCheckResult> CheckAsync(
        string currentVersion,
        HttpClient? httpClient = null,
        string latestReleaseUrl = DefaultLatestReleaseUrl,
        CancellationToken cancellationToken = default)
    {
        bool ownsClient = httpClient is null;
        HttpClient client = httpClient ?? new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
        })
        {
            Timeout = TimeSpan.FromSeconds(3),
        };

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Head, latestReleaseUrl);
            req.Headers.UserAgent.ParseAdd("GardenSandbox-UpdateCheck");
            using HttpResponseMessage resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            if (resp.StatusCode is not (HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.RedirectKeepVerb or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect))
            {
                return new UpdateCheckResult(false, NormalizeTag(currentVersion), null, latestReleaseUrl);
            }

            string? latestTag = ExtractTagFromLocation(resp.Headers.Location);
            if (latestTag is null)
            {
                return new UpdateCheckResult(false, NormalizeTag(currentVersion), null, latestReleaseUrl);
            }

            bool available = IsNewerVersion(currentVersion, latestTag);
            return new UpdateCheckResult(available, NormalizeTag(currentVersion), latestTag, latestReleaseUrl);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return new UpdateCheckResult(false, NormalizeTag(currentVersion), null, latestReleaseUrl);
        }
        finally
        {
            if (ownsClient)
            {
                client.Dispose();
            }
        }
    }

    private static string NormalizeTag(string raw)
    {
        string trimmed = raw.Trim();
        return trimmed.StartsWith('v') || trimmed.StartsWith('V') ? trimmed : "v" + trimmed;
    }
}
