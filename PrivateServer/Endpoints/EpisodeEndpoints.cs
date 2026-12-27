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

            object?[] payload = MessagePack.MessagePackSerializer.Deserialize<object?[]>(
                body,
                MessagePack.MessagePackSerializerOptions.Standard.WithResolver(MessagePack.Resolvers.ContractlessStandardResolver.Instance));
            if (payload is null || payload.Length < 2 || payload[1] is null)
            {
                return Results.BadRequest("Expected [isSequenceUpdate, episodeId, locationId].");
            }

            long episodeId = Convert.ToInt64(payload[1]);
            long? locationId = payload.Length > 2 && payload[2] is not null
                ? Convert.ToInt64(payload[2])
                : null;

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
                        byte[] sceneBytes = await communityResp.Content.ReadAsByteArrayAsync(ct);
                        if (BestHttpCacheSync.TryValidateSceneBin(sceneBytes, sceneId, out _))
                        {
                            Directory.CreateDirectory(scenesCacheDir);
                            string tmpPath = cachedBinPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                            await File.WriteAllBytesAsync(tmpPath, sceneBytes, ct);
                            File.Move(tmpPath, cachedBinPath, overwrite: true);
                            return MsgPackResults.Ok(new object[] { $"local/scenes/{sceneId}.bin" });
                        }
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException)
                {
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
            catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException)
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

                Directory.CreateDirectory(scenesCacheDir);
                string tempPath = cachedPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                await File.WriteAllTextAsync(tempPath, text, ct);
                File.Move(tempPath, cachedPath, overwrite: true);

                return MsgPackResults.Ok(new object[] { text });
            }
        });

        app.MapPost("/api/episode/scenes/{sceneId:long}/branchSelection/{selId:long}", (
            long sceneId,
            long selId,
            SaveStore saveStore) =>
        {
            long branchMasterId = selId >= 10 ? selId / 10 : selId;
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
                : (req.SelectionId >= 10 ? req.SelectionId / 10 : req.SelectionId);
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

    public sealed record SceneBranchSetRequest(long SceneId, long BranchMasterId, long SelectionId);
    public sealed record SceneBranchResetRequest(long? SceneId = null, long? BranchMasterId = null);
}
