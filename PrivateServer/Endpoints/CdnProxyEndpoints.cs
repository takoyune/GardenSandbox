using PrivateServer.State;

namespace PrivateServer.Endpoints;

public static class CdnProxyEndpoints
{
    public static IEndpointRouteBuilder MapCdnProxyEndpoints(
        this IEndpointRouteBuilder app,
        string cacheRoot,
        string masterDataPath)
    {
        string fullCacheRoot = Path.GetFullPath(cacheRoot);
        string fullMasterDataPath = Path.GetFullPath(masterDataPath);

        app.MapGet("/cdn/production-private/local/master_data.bin", async (
            IConfiguration config,
            IHttpClientFactory httpClientFactory,
            ILoggerFactory loggerFactory,
            SaveStore saveStore,
            HttpResponse resp,
            CancellationToken ct) =>
        {
            if (!File.Exists(fullMasterDataPath))
            {
                return Results.NotFound();
            }

            byte[] bytes = await File.ReadAllBytesAsync(fullMasterDataPath, ct);
            if (config.GetValue("PrivateServer:AnnotateEpisodeAvailability", true))
            {
                try
                {
                    string scenesDir = Path.GetFullPath(Path.Combine(fullCacheRoot, "episode_scenes"));
                    HashSet<long> localIds = PrivateServer.State.EpisodeAvailability.ScanLocalSceneIds(scenesDir);
                    (HashSet<long>? ghIds, HashSet<long>? missingIds) =
                        await PrivateServer.State.EpisodeAvailability.GetRemoteSceneAvailabilityAsync(
                            config["PrivateServer:CommunityScenesBaseUrl"],
                            httpClientFactory,
                            ct);
                    bool enableJpCollab = saveStore.IsJpCollabPreviewEnabled();
                    IReadOnlyDictionary<long, string> eventReruns = saveStore.GetEventReruns();
                    byte[] annotated = PrivateServer.State.EpisodeAvailability.AnnotateMasterDataBytes(
                        bytes,
                        localIds,
                        ghIds,
                        missingIds,
                        enableJpCollab,
                        eventReruns);
                    loggerFactory.CreateLogger("PrivateServer.EpisodeAvailability")
                        .LogInformation(
                            "master_data.bin annotate: local={Local} gh={Gh} missing={Missing} jpCollab={JpCollab} inLen={InLen} outLen={OutLen}",
                            localIds.Count,
                            ghIds?.Count ?? -1,
                            missingIds?.Count ?? -1,
                            enableJpCollab,
                            bytes.Length,
                            annotated.Length);
                    bytes = annotated;
                }
                catch (Exception ex)
                {
                    loggerFactory.CreateLogger("PrivateServer.EpisodeAvailability")
                        .LogWarning(ex, "Failed to annotate master_data.bin");
                }
            }

            return CdnBytesResult(resp, bytes, "master_data.bin");
        });

        app.MapGet("/cdn/production-private/local/scenes/{sceneId:long}.bin", async (long sceneId, HttpResponse resp, CancellationToken ct) =>
        {
            if (sceneId <= 0)
            {
                return Results.BadRequest("Invalid sceneId.");
            }

            string scenesDir = Path.GetFullPath(Path.Combine(fullCacheRoot, "episode_scenes"));
            string scenePath = Path.GetFullPath(Path.Combine(scenesDir, $"{sceneId}.bin"));
            string scenesPrefix = scenesDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            if (!scenePath.StartsWith(scenesPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return Results.BadRequest("Invalid sceneId.");
            }

            if (!File.Exists(scenePath))
            {
                return Results.NotFound();
            }

            byte[] bytes = await File.ReadAllBytesAsync(scenePath, ct);
            return CdnBytesResult(resp, bytes, $"{sceneId}.bin");
        });

        app.MapGet("/cdn/production-private/local/empty_scene/{sceneId:long}.bin", (long sceneId) =>
        {
            string configJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                Phrase = new
                {
                    SpeakerName = "Private Server",
                    Text = $"Offline / uncached scene (ID {sceneId}). Connect online once or press Skip to continue.",
                },
            });
            var singleFrame = new object?[]
            {
                new object?[] { 1, sceneId, null, null, configJson },
            };
            byte[] payload = MessagePack.MessagePackSerializer.Serialize(
                singleFrame,
                MessagePack.MessagePackSerializerOptions.Standard.WithResolver(MessagePack.Resolvers.ContractlessStandardResolver.Instance));
            return Results.Bytes(payload, "application/octet-stream");
        });

        app.MapGet("/cdn/production-private/local/{**rest}", () => Results.NotFound());

        app.MapGet("/cdn/{**path}", async (
            string path,
            HttpRequest req,
            HttpResponse resp,
            IHttpClientFactory httpClientFactory,
            CancellationToken ct) =>
        {
            if (!TryResolveCachePath(fullCacheRoot, path, out string localPath, out string normalizedUrlPath))
            {
                return Results.BadRequest("Invalid CDN path.");
            }

            bool isMutableDirectText = normalizedUrlPath.Contains("/LocalizeStrings/", StringComparison.OrdinalIgnoreCase);
            if (!isMutableDirectText && File.Exists(localPath))
            {
                byte[] cachedBytes = await File.ReadAllBytesAsync(localPath, ct);
                if (IsValidBundleOrAsset(cachedBytes, normalizedUrlPath))
                {
                    return CdnBytesResult(resp, cachedBytes, normalizedUrlPath);
                }
            }

            string upstreamUrl = $"https://yeuv.rwmoju.com/{normalizedUrlPath}{req.QueryString}";
            HttpClient client = httpClientFactory.CreateClient("CdnUpstream");
            HttpResponseMessage upstreamResp;
            try
            {
                upstreamResp = await client.GetAsync(upstreamUrl, ct);
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException)
            {
                if (isMutableDirectText && File.Exists(localPath))
                {
                    byte[] staleBytes = await File.ReadAllBytesAsync(localPath, ct);
                    return CdnBytesResult(resp, staleBytes, normalizedUrlPath);
                }

                if (TryFindSiblingBundleCache(fullCacheRoot, normalizedUrlPath, out string offlineSiblingPath))
                {
                    byte[] siblingBytes = await File.ReadAllBytesAsync(offlineSiblingPath, ct);
                    if (IsValidBundleOrAsset(siblingBytes, normalizedUrlPath))
                    {
                        return CdnBytesResult(resp, siblingBytes, normalizedUrlPath);
                    }
                }

                return Results.StatusCode(StatusCodes.Status502BadGateway);
            }

            using (upstreamResp)
            {
                if (!upstreamResp.IsSuccessStatusCode)
                {
                    if (isMutableDirectText && File.Exists(localPath))
                    {
                        byte[] staleBytes = await File.ReadAllBytesAsync(localPath, ct);
                        return CdnBytesResult(resp, staleBytes, normalizedUrlPath);
                    }

                    if (TryFindSiblingBundleCache(fullCacheRoot, normalizedUrlPath, out string fallbackSiblingPath))
                    {
                        byte[] siblingBytes = await File.ReadAllBytesAsync(fallbackSiblingPath, ct);
                        if (IsValidBundleOrAsset(siblingBytes, normalizedUrlPath))
                        {
                            return CdnBytesResult(resp, siblingBytes, normalizedUrlPath);
                        }
                    }

                    return Results.StatusCode((int)upstreamResp.StatusCode);
                }

                const int maxCdnAssetBytes = 128 * 1024 * 1024;
                long? expectedLen = upstreamResp.Content.Headers.ContentLength;
                if (expectedLen is long overLen && overLen > maxCdnAssetBytes)
                {
                    return Results.StatusCode(StatusCodes.Status502BadGateway);
                }

                await using Stream upstreamStream = await upstreamResp.Content.ReadAsStreamAsync(ct);
                byte[]? bytes = await IoHelpers.ReadStreamBoundedAsync(upstreamStream, maxCdnAssetBytes, ct);
                if (bytes is null || (expectedLen is long len && bytes.Length != len) || !IsValidBundleOrAsset(bytes, normalizedUrlPath))
                {
                    return Results.StatusCode(StatusCodes.Status502BadGateway);
                }

                await IoHelpers.WriteFileAtomicAsync(localPath, bytes, ct);

                return CdnBytesResult(resp, bytes, normalizedUrlPath);
            }
        });

        return app;
    }

    private static IResult CdnBytesResult(HttpResponse resp, byte[] bytes, string path)
    {
        if (bytes.Length >= 2 && bytes[0] == 0x1F && bytes[1] == 0x8B)
        {
            resp.Headers.ContentEncoding = "gzip";
        }

        string contentType = path.Contains(".json", StringComparison.OrdinalIgnoreCase)
            ? "application/json"
            : "application/octet-stream";
        return Results.Bytes(bytes, contentType);
    }

    private static bool IsValidBundleOrAsset(byte[] bytes, string path)
    {
        if (bytes.Length == 0)
        {
            return false;
        }

        if (!path.EndsWith(".bundle", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Verify UnityFS header declared size (big-endian uint64 after format + 2 null-terminated strings)
        if (bytes.Length >= 20 &&
            bytes[0] == (byte)'U' && bytes[1] == (byte)'n' && bytes[2] == (byte)'i' &&
            bytes[3] == (byte)'t' && bytes[4] == (byte)'y' && bytes[5] == (byte)'F' &&
            bytes[6] == (byte)'S' && bytes[7] == 0)
        {
            int idx = 12;
            while (idx < bytes.Length && bytes[idx] != 0) idx++;
            idx++;
            while (idx < bytes.Length && bytes[idx] != 0) idx++;
            idx++;
            if (idx + 8 > bytes.Length)
            {
                return false;
            }
            ulong declaredSize = System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(bytes.AsSpan(idx, 8));
            return (ulong)bytes.Length == declaredSize;
        }

        return true;
    }

    private static bool TryResolveCachePath(
        string fullCacheRoot,
        string rawPath,
        out string localPath,
        out string normalizedUrlPath)
    {
        localPath = string.Empty;
        normalizedUrlPath = string.Empty;

        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return false;
        }

        string[] segments = rawPath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return false;
        }

        foreach (string seg in segments)
        {
            string decoded = Uri.UnescapeDataString(seg);
            if (seg == "." || seg == ".." ||
                decoded == "." || decoded == ".." ||
                decoded.Contains("..", StringComparison.Ordinal) ||
                decoded.IndexOfAny(new[] { '/', '\\' }) >= 0 ||
                seg.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                return false;
            }
        }

        string combined = Path.GetFullPath(Path.Combine(new[] { fullCacheRoot }.Concat(segments).ToArray()));
        string rootWithSep = fullCacheRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        if (!combined.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        localPath = combined;
        normalizedUrlPath = string.Join('/', segments);
        return true;
    }

    private static bool TryFindSiblingBundleCache(
        string fullCacheRoot,
        string normalizedUrlPath,
        out string siblingPath)
    {
        siblingPath = string.Empty;
        if (!normalizedUrlPath.EndsWith(".bundle", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string[] segments = normalizedUrlPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        // Expected shape: production-public/<version-prefix>/BundleAssets/.../<hash>.bundle
        if (segments.Length < 4 || !string.Equals(segments[0], "production-public", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string requestedPrefix = segments[1];
        string prodPublicDir = Path.GetFullPath(Path.Combine(fullCacheRoot, segments[0]));
        if (!Directory.Exists(prodPublicDir))
        {
            return false;
        }

        string[] relativeSubPath = segments.Skip(2).ToArray();
        string prodPrefix = prodPublicDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        IEnumerable<string> siblingDirs;
        try
        {
            siblingDirs = Directory.EnumerateDirectories(prodPublicDir)
                .OrderByDescending(Directory.GetLastWriteTimeUtc);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }

        foreach (string dir in siblingDirs)
        {
            string dirName = Path.GetFileName(dir);
            if (string.Equals(dirName, requestedPrefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string candidate = Path.GetFullPath(Path.Combine(new[] { dir }.Concat(relativeSubPath).ToArray()));
            if (candidate.StartsWith(prodPrefix, StringComparison.OrdinalIgnoreCase) && File.Exists(candidate))
            {
                siblingPath = candidate;
                return true;
            }
        }

        return false;
    }
}
