using PrivateServer.Codec;
using PrivateServer.State;

namespace PrivateServer.Endpoints;

public static class AuthAndBootEndpoints
{
    public static IEndpointRouteBuilder MapAuthAndBootEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/environment/envConfiguration", (HttpRequest req, IConfiguration config) =>
        {
            string baseUrl = req.Host.HasValue
                ? $"{req.Scheme}://{req.Host}"
                : "http://127.0.0.1:5055";

            string defaultAssets = $"{baseUrl}/cdn/production-public/69-71b17854-c4f7-4272-b037-23ca864b271d/BundleAssets/";
            string defaultStatic = $"{baseUrl}/cdn/production-public/f99e9fcd-ac02-4eb2-9faa-4a32ba544f67/DirectAssets/";
            string configuredAssets = config["PrivateServer:AssetsUrl"] ?? string.Empty;
            string configuredStatic = config["PrivateServer:StaticContentUrl"] ?? string.Empty;

            var result = new
            {
                backendUrl = baseUrl,
                maintenanceUrl = "",
                assetsUrl = string.IsNullOrWhiteSpace(configuredAssets) ? defaultAssets : configuredAssets,
                isDebugMode = false,
                isAdult = true,
                staticContentUrl = string.IsNullOrWhiteSpace(configuredStatic) ? defaultStatic : configuredStatic,
                masterDataUrl = $"{baseUrl}/cdn/production-private/",
                paymentHandlerUrl = "",
                isMaintenance = false,
                contactFormUrl = "",
                appId = "283",
                isSandbox = false,
                isSubscription = false,
            };

            return Results.Json(new { result });
        });

        IResult BuildAuthResult(SaveStore saveStore)
        {
            SaveProfile profile = saveStore.GetProfile();
            object?[] accountToken = { 1, "local-auth-token", false };
            object?[] authResult =
            {
                accountToken,
                false,                               // IsMaintenance
                true,                                // IsPrologueClear
                (int)profile.User.WorldMasterId,     // WorldId (2)
                profile.User.Code,                   // UserCode ("LOCALPRIV01")
                true,                                // IsSuccess
                profile.User.PlayerRank,             // PlayerRank (50)
                false,                               // DataLinkaged
                null,                                // GuestUpgradeToken
                null,                                // GameAccountId
            };

            return MsgPackOk(authResult);
        }

        app.MapPost("/api/Account/erolabs/auth", (SaveStore saveStore) => BuildAuthResult(saveStore));
        app.MapPost("/api/Account/steamworks/auth", (SaveStore saveStore) => BuildAuthResult(saveStore));
        app.MapPost("/api/Account/Dmm/auth", (SaveStore saveStore) => BuildAuthResult(saveStore));
        app.MapPost("/api/Account/dmmClient/auth", (SaveStore saveStore) => BuildAuthResult(saveStore));

        app.MapPost("/api/steamworks/canStart", () => MsgPackOk(true));
        app.MapGet("/api/steamworks/canStart", () => MsgPackOk(true));
        app.MapPost("/api/steamworks/finalizePayments", () => MsgPackOk(Array.Empty<object?>()));
        app.MapPost("/api/erolabs/finalizePayments", () => MsgPackOk(Array.Empty<object?>()));

        // Mini-game endpoints (eatRun, stepClimb, waterfallDodge)
        app.MapPost("/api/miniGame/{id:long}/{mode}/start", (long id, string mode) => MsgPackOk(Array.Empty<object?>()));
        app.MapPost("/api/miniGame/{id:long}/{mode}/end", (long id, string mode) => MsgPackOk(Array.Empty<object?>()));
        app.MapGet("/api/miniGame/{id:long}/{mode}/ranking/inCircle", (long id, string mode) => MsgPackOk(Array.Empty<object?>()));
        app.MapGet("/api/miniGame/{id:long}/ranking/inCircle", (long id) => MsgPackOk(Array.Empty<object?>()));

        app.MapGet("/api/worlds", (SaveStore saveStore) =>
        {
            SaveProfile profile = saveStore.GetProfile();
            object?[] ownUser =
            {
                profile.User.Name,
                profile.User.PlayerRank,
                8L,     // ThumbnailFrameMasterId (Mtag 25; 13505 is a user entity id, not a master id)
                profile.Characters.Count > 0 ? profile.Characters[0].CharacterMasterId : 100201L,
                null,   // MemoryMasterId
                10001L, // PlayerThumbnailMasterId
            };
            object?[] world2 =
            {
                1,          // Order
                0,          // ViewType
                2L,         // WorldMasterId
                "World 01-02",
                null,       // LogoAssetId
                ownUser,    // User (OwnUser)
            };
            object?[] worldGroup =
            {
                1,          // Order
                0,          // ViewType
                "World 01",
                null,       // LogoAssetId
                new object?[] { world2 },
            };
            object?[] worldResult =
            {
                new object?[] { worldGroup }, // WorldGroups
                1,                            // JoinedWorldCount
                null,                         // LastJoinedAt
            };

            return MsgPackOk(worldResult);
        });

        app.MapPost("/api/worlds/{worldId:long}/login", (long worldId) =>
        {
            object?[] accountToken = { 1, "local-session-token", false };
            return MsgPackOk(accountToken);
        });

        app.MapGet("/api/data/master", (IConfiguration config) =>
        {
            string version = "local_1";
            long publishTs = 1797481324L;
            if (config.GetValue("PrivateServer:AnnotateEpisodeAvailability", true))
            {
                string cacheRoot = config["PrivateServer:CacheDir"]
                    ?? Path.Combine(AppContext.BaseDirectory, "cache");
                int localCount = EpisodeAvailability.ScanLocalSceneIds(
                    Path.Combine(cacheRoot, "episode_scenes")).Count;
                version = $"local_6_{localCount}";
                publishTs += localCount + 3;
            }

            object?[] manifest = { "local/master_data.bin", "", version, publishTs };
            return MsgPackOk(manifest);
        });

        app.MapGet("/api/data/user", (SaveStore saveStore) =>
        {
            List<object?[]> objects = saveStore.GetUserDataObjects();
            return MsgPackOk(objects);
        });

        app.MapPost("/api/account/birthday", () => MsgPackOk(new object[] { true }));
        app.MapPost("/api/account/ageSegment", () => MsgPackOk(new object[] { true }));
        app.MapPost("/api/inboxes/check", () => MsgPackOk(new object[] { false }));
        app.MapPost("/api/announcements/images", () => MsgPackOk(Array.Empty<object?>()));
        app.MapPost("/api/tutorial/progress", () => MsgPackOk(Array.Empty<object?>()));
        app.MapPost("/api/tracking/trackEvent", () => MsgPackOk(new object[] { true }));

        // Catch-all for unmapped /api/* endpoints so client doesn't NRE on 404
        app.Map("/api/{**rest}", (HttpRequest req, IConfiguration config, ILoggerFactory loggerFactory) =>
        {
            ILogger logger = loggerFactory.CreateLogger("PrivateServer.UnhandledApi");
            logger.LogWarning("[UnhandledApi] {Method} {Path}{QueryString}", req.Method, req.Path, req.QueryString);

            if (string.Equals(config["PrivateServer:StrictUnhandledApi"], "true", StringComparison.OrdinalIgnoreCase))
            {
                return Results.StatusCode(StatusCodes.Status501NotImplemented);
            }

            if (ShouldReturnBooleanFallback(req.Method, req.Path.Value))
            {
                return MsgPackOk(new object[] { true });
            }

            return MsgPackOk(Array.Empty<object?>());
        });

        return app;
    }

    private static bool ShouldReturnBooleanFallback(string method, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return HttpMethods.IsPost(method);
        }

        string trimmed = path.TrimEnd('/');
        if (trimmed.EndsWith("/read", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("/accept", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("/view", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("/viewed", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("/openViewed", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("/tutorialViewed", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("/setFirstViewed", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!HttpMethods.IsPost(method))
        {
            return false;
        }

        bool looksLikeListRoute =
            trimmed.EndsWith("/list", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("/images", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("/recommendations", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("/invitations", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("/requests", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("/members", StringComparison.OrdinalIgnoreCase);

        return !looksLikeListRoute;
    }

    internal static IResult MsgPackOk<T>(T result) => MsgPackResults.Ok(result);
}
