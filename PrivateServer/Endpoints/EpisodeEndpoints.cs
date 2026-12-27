using PrivateServer.Codec;
using PrivateServer.State;

namespace PrivateServer.Endpoints;

public static class EpisodeEndpoints
{
    public static IEndpointRouteBuilder MapEpisodeEndpoints(
        this IEndpointRouteBuilder app,
        string cacheRoot)
    {
        string scenesCacheDir = Path.Combine(Path.GetFullPath(cacheRoot), "episode_scenes");

        app.MapPost("/api/episodes/read", async (HttpRequest req, SaveStore saveStore, CancellationToken ct) =>
        {
            using var ms = new MemoryStream();
            await req.Body.CopyToAsync(ms, ct);
            byte[] body = ms.ToArray();

            if (body.Length == 0)
            {
                return Results.BadRequest("Empty episode read payload.");
            }

            object?[]? payload;
            try
            {
                payload = MessagePack.MessagePackSerializer.Deserialize<object?[]>(
                    body,
                    MessagePack.MessagePackSerializerOptions.Standard.WithResolver(MessagePack.Resolvers.ContractlessStandardResolver.Instance));
            }
            catch (MessagePack.MessagePackSerializationException)
            {
                return Results.BadRequest("Invalid MessagePack episode read payload.");
            }

            if (payload is null || payload.Length < 2 || !TryToLong(payload[1], out long episodeId))
            {
                return Results.BadRequest("Expected [isSequenceUpdate, episodeId, locationId].");
            }

            long? locationId = null;
            if (payload.Length > 2 && payload[2] is not null)
            {
                if (!TryToLong(payload[2], out long parsedLocationId))
                {
                    return Results.BadRequest("Expected numeric locationId.");
                }

                locationId = parsedLocationId;
            }

            bool isSequenceUpdate = payload[0] is bool b && b;
            saveStore.MarkEpisodeRead(episodeId, locationId);
            object?[]? present = null;
            if (isSequenceUpdate)
            {
                var updated = saveStore.AdvanceLocationForEpisode(episodeId, locationId);
                if (updated is not null)
                {
                    object?[] locDto = { updated.Value.LocationMasterId, updated.Value.LocationMasterId, updated.Value.MaxSequence, updated.Value.MaxSequence, DateTimeOffset.UtcNow, 0 };
                    present = new object?[] { new object?[] { 75, locDto } };
                }
            }

            return MsgPackResults.Ok(new object[] { true }, present: present);
        });

        app.MapPost("/api/episodes/{episodeId:long}/read", (long episodeId, SaveStore saveStore) =>
        {
            saveStore.MarkEpisodeRead(episodeId);
            return MsgPackResults.Ok(new object[] { true });
        });

        app.MapGet("/api/episode/scenes/{sceneId:long}/dataSource", async (
            long sceneId,
            SaveStore saveStore,
            ILoggerFactory loggerFactory,
            IConfiguration config,
            IHttpClientFactory httpClientFactory,
            CancellationToken ct) =>
        {
            if (sceneId <= 0)
            {
                return Results.BadRequest("Invalid sceneId.");
            }

            long effectiveSceneId = saveStore.ResolveEffectiveSceneId(sceneId);
            if (effectiveSceneId != sceneId)
            {
                loggerFactory.CreateLogger("EpisodeEndpoints")
                    .LogInformation("[RouteSwap] Requested scene {Requested} -> serving Route B scene {Effective}", sceneId, effectiveSceneId);
            }

            sceneId = effectiveSceneId;
            string cachedBinPath = Path.Combine(scenesCacheDir, $"{sceneId}.bin");
            if (File.Exists(cachedBinPath))
            {
                return MsgPackResults.Ok(new object[] { $"local/scenes/{sceneId}.bin" });
            }

            string cachedPath = Path.Combine(scenesCacheDir, $"{sceneId}.json");
            if (File.Exists(cachedPath))
            {
                string cachedJson = await File.ReadAllTextAsync(cachedPath, ct);
                return MsgPackResults.Ok(new object[] { cachedJson });
            }

            string? communityBaseUrl = config["PrivateServer:CommunityScenesBaseUrl"];
            if (!string.IsNullOrWhiteSpace(communityBaseUrl))
            {
                string communityUrl = communityBaseUrl.TrimEnd('/') + "/" + sceneId + ".bin";
                try
                {
                    HttpClient cdnClient = httpClientFactory.CreateClient("CdnUpstream");
                    using HttpResponseMessage communityResp = await cdnClient.GetAsync(communityUrl, HttpCompletionOption.ResponseHeadersRead, ct);
                    if (communityResp.IsSuccessStatusCode &&
                        !(communityResp.Content.Headers.ContentLength is long len && len > BestHttpCacheSync.MaxSceneBinBytes))
                    {
                        await using Stream communityStream = await communityResp.Content.ReadAsStreamAsync(ct);
                        byte[]? sceneBytes = await IoHelpers.ReadStreamBoundedAsync(communityStream, BestHttpCacheSync.MaxSceneBinBytes, ct);
                        if (sceneBytes is not null && BestHttpCacheSync.TryValidateSceneBin(sceneBytes, sceneId, out _))
                        {
                            await IoHelpers.WriteFileAtomicAsync(cachedBinPath, sceneBytes, ct);
                            return MsgPackResults.Ok(new object[] { $"local/scenes/{sceneId}.bin" });
                        }
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
                {
                    loggerFactory.CreateLogger("EpisodeEndpoints")
                        .LogDebug(ex, "Community scene fetch failed for {SceneId}", sceneId);
                }
            }

            HttpClient client = httpClientFactory.CreateClient("ApiUpstream");
            HttpResponseMessage upstreamResp;
            try
            {
                upstreamResp = await client.GetAsync(
                    $"https://www.liminalprotocol.com/api/episode/scenes/{sceneId}/dataSource",
                    ct);
            }
            catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
            {
                return MsgPackResults.Ok(new object[] { $"local/empty_scene/{sceneId}.bin" });
            }

            using (upstreamResp)
            {
                if (!upstreamResp.IsSuccessStatusCode)
                {
                    // Offline / unauthenticated fallback: return a relative CDN path to a 1-frame MessagePack SceneFrameMaster[].
                    return MsgPackResults.Ok(new object[] { $"local/empty_scene/{sceneId}.bin" });
                }

                byte[] bytes = await upstreamResp.Content.ReadAsByteArrayAsync(ct);
                string? mediaType = upstreamResp.Content.Headers.ContentType?.MediaType;
                if (mediaType != null && mediaType.Contains("msgpack", StringComparison.OrdinalIgnoreCase))
                {
                    return Results.Bytes(bytes, "application/vnd.msgpack");
                }

                string text = System.Text.Encoding.UTF8.GetString(bytes);
                try
                {
                    using var _ = System.Text.Json.JsonDocument.Parse(text);
                }
                catch (System.Text.Json.JsonException)
                {
                    return MsgPackResults.Ok(new object[] { $"local/empty_scene/{sceneId}.bin" });
                }

                await IoHelpers.WriteTextAtomicAsync(cachedPath, text, ct);

                return MsgPackResults.Ok(new object[] { text });
            }
        });

        app.MapPost("/api/episode/scenes/{sceneId:long}/branchSelection/{selId:long}", (
            long sceneId,
            long selId,
            SaveStore saveStore) =>
        {
            if (selId <= 0 || sceneId < 0)
            {
                return Results.BadRequest("sceneId must be >= 0 and selId must be > 0.");
            }

            long branchMasterId = ResolveBranchMasterId(selId);
            SceneBranchRecord rec = saveStore.SetSceneBranch(sceneId, branchMasterId, selId);
            object?[] present =
            {
                new object?[] { SaveStore.SceneBranchObjectTag, new object?[] { rec.Id, rec.BranchMasterId, rec.SelectionId } },
            };
            return MsgPackResults.Ok(new object[] { true }, present: present);
        });

        app.MapGet("/sandbox/choices", (SaveStore saveStore) =>
            Results.Json(saveStore.GetSceneBranches()));

        app.MapPost("/sandbox/choices/set", (SceneBranchSetRequest req, SaveStore saveStore) =>
        {
            if (req.SelectionId <= 0)
            {
                return Results.BadRequest(new { error = "selectionId must be > 0" });
            }

            long branchMasterId = req.BranchMasterId > 0
                ? req.BranchMasterId
                : ResolveBranchMasterId(req.SelectionId);
            SceneBranchRecord rec = saveStore.SetSceneBranch(req.SceneId, branchMasterId, req.SelectionId);
            return Results.Json(rec);
        });

        app.MapPost("/sandbox/choices/reset", (SceneBranchResetRequest? req, SaveStore saveStore) =>
        {
            int removed = saveStore.ResetSceneBranches(req?.SceneId, req?.BranchMasterId);
            return Results.Json(new { removed });
        });

        return app;
    }

    private static long ResolveBranchMasterId(long selId) => selId >= 10 ? selId / 10 : selId;

    private static bool TryToLong(object? value, out long result)
    {
        switch (value)
        {
            case long l: result = l; return true;
            case int i: result = i; return true;
            case short s: result = s; return true;
            case byte b: result = b; return true;
            case ulong ul when ul <= long.MaxValue: result = (long)ul; return true;
            case uint ui: result = ui; return true;
            case ushort us: result = us; return true;
            case sbyte sb: result = sb; return true;
            case string str when long.TryParse(str, out long parsed): result = parsed; return true;
            default: result = 0; return false;
        }
    }

    public sealed record SceneBranchSetRequest(long SceneId, long BranchMasterId, long SelectionId);
    public sealed record SceneBranchResetRequest(long? SceneId = null, long? BranchMasterId = null);
}
