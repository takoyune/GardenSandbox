namespace PrivateServerRedirect;

public static class UrlRewriter
{
    public const string LocalApiOrigin = "http://127.0.0.1:5055";
    public const string LocalWsOrigin = "ws://127.0.0.1:5055";
    public const string LocalCdnOrigin = "http://127.0.0.1:5055/cdn";

    public static bool TryRewriteUrl(string? url, out string rewritten)
    {
        rewritten = string.Empty;
        if (string.IsNullOrEmpty(url))
        {
            return false;
        }

        if (TryReplaceHostPrefix(url, "https://www.liminalprotocol.com", LocalApiOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "http://www.liminalprotocol.com", LocalApiOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "https://liminalprotocol.com", LocalApiOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "http://liminalprotocol.com", LocalApiOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "wss://www.liminalprotocol.com", LocalWsOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "ws://www.liminalprotocol.com", LocalWsOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "wss://liminalprotocol.com", LocalWsOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "ws://liminalprotocol.com", LocalWsOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "https://api-game-eastus2.muvluv-girls-garden.com", LocalApiOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "http://api-game-eastus2.muvluv-girls-garden.com", LocalApiOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "wss://api-game-eastus2.muvluv-girls-garden.com", LocalWsOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "ws://api-game-eastus2.muvluv-girls-garden.com", LocalWsOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "https://api-game-eastasia.muvluv-girls-garden.com", LocalApiOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "http://api-game-eastasia.muvluv-girls-garden.com", LocalApiOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "wss://api-game-eastasia.muvluv-girls-garden.com", LocalWsOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "ws://api-game-eastasia.muvluv-girls-garden.com", LocalWsOrigin, out rewritten))
        {
            return true;
        }

        if (TryReplaceHostPrefix(url, "https://yeuv.rwmoju.com", LocalCdnOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "http://yeuv.rwmoju.com", LocalCdnOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "https://assets-eastus2.muvluv-girls-garden.com", LocalCdnOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "http://assets-eastus2.muvluv-girls-garden.com", LocalCdnOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "https://assets-eastasia.muvluv-girls-garden.com", LocalCdnOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "http://assets-eastasia.muvluv-girls-garden.com", LocalCdnOrigin, out rewritten))
        {
            return true;
        }

        // Future-proof: match any regional Azure host like api-game-<region>.muvluv-girls-garden.com or assets-<region>.muvluv-girls-garden.com
        if (TryRewriteRegionalHost(url, out rewritten))
        {
            return true;
        }

        return false;
    }

    private static bool TryRewriteRegionalHost(string url, out string rewritten)
    {
        rewritten = string.Empty;
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        string host = uri.Host;
        const string suffix = ".muvluv-girls-garden.com";
        if (!host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string sub = host[..^suffix.Length];
        string? targetOrigin = null;
        if (sub.Equals("api-game", StringComparison.OrdinalIgnoreCase) ||
            (sub.StartsWith("api-game-", StringComparison.OrdinalIgnoreCase) && IsSimpleRegionLabel(sub["api-game-".Length..])))
        {
            if (uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) || uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase))
            {
                targetOrigin = LocalApiOrigin;
            }
            else if (uri.Scheme.Equals("wss", StringComparison.OrdinalIgnoreCase) || uri.Scheme.Equals("ws", StringComparison.OrdinalIgnoreCase))
            {
                targetOrigin = LocalWsOrigin;
            }
        }
        else if (sub.Equals("assets", StringComparison.OrdinalIgnoreCase) ||
                 (sub.StartsWith("assets-", StringComparison.OrdinalIgnoreCase) && IsSimpleRegionLabel(sub["assets-".Length..])))
        {
            if (uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) || uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase))
            {
                targetOrigin = LocalCdnOrigin;
            }
        }

        if (targetOrigin is null)
        {
            return false;
        }

        int pathStart = url.IndexOf("://", StringComparison.Ordinal);
        if (pathStart < 0)
        {
            return false;
        }

        int afterHost = url.IndexOfAny(new[] { '/', '?', '#' }, pathStart + 3);
        rewritten = afterHost >= 0 ? targetOrigin + url[afterHost..] : targetOrigin;
        return true;
    }

    private static bool IsSimpleRegionLabel(string label)
    {
        if (label.Length == 0)
        {
            return false;
        }

        foreach (char c in label)
        {
            if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryReplaceHostPrefix(string url, string sourceOrigin, string targetOrigin, out string rewritten)
    {
        if (url.StartsWith(sourceOrigin, StringComparison.OrdinalIgnoreCase))
        {
            int nextIndex = sourceOrigin.Length;
            if (url.Length == nextIndex || url[nextIndex] is '/' or '?' or '#' or ':')
            {
                rewritten = targetOrigin + url[nextIndex..];
                return true;
            }
        }

        rewritten = string.Empty;
        return false;
    }
}
