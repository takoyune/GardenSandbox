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
            TryReplaceHostPrefix(url, "ws://liminalprotocol.com", LocalWsOrigin, out rewritten))
        {
            return true;
        }

        if (TryReplaceHostPrefix(url, "https://yeuv.rwmoju.com", LocalCdnOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "http://yeuv.rwmoju.com", LocalCdnOrigin, out rewritten))
        {
            return true;
        }

        return false;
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
