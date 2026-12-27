using System.Diagnostics;
using PrivateServer.Endpoints;
using PrivateServer.State;

var builder = WebApplication.CreateBuilder(args);

string logPath = builder.Configuration["PrivateServer:LogPath"]
    ?? Path.Combine(AppContext.BaseDirectory, "private_server.log");
if (!AppDomain.CurrentDomain.FriendlyName.Contains("testhost", StringComparison.OrdinalIgnoreCase))
{
    builder.Logging.AddProvider(new OverwriteFileLoggerProvider(logPath));
}

string? envUrl = Environment.GetEnvironmentVariable("PRIVATE_SERVER_URL");
if (!string.IsNullOrWhiteSpace(envUrl))
{
    builder.WebHost.UseUrls(envUrl);
}
else if (!args.Any(a => a.StartsWith("--urls", StringComparison.OrdinalIgnoreCase)) &&
         string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")))
{
    builder.WebHost.UseUrls("http://127.0.0.1:5055");
}

builder.Services.AddHttpClient("CdnUpstream");
builder.Services.AddHttpClient("ApiUpstream");

builder.Services.AddSingleton(sp =>
{
    IConfiguration config = sp.GetRequiredService<IConfiguration>();
    string savePath = config["PrivateServer:SavePath"]
        ?? Path.Combine(AppContext.BaseDirectory, "data", "private_save.json");
    string resolvedMasterPath = ResolveMasterDataPath(config);

    return new SaveStore(savePath, File.Exists(resolvedMasterPath) ? resolvedMasterPath : null);
});

var app = builder.Build();
string cacheRoot = app.Configuration["PrivateServer:CacheDir"]
    ?? Path.Combine(AppContext.BaseDirectory, "cache");
string masterPath = ResolveMasterDataPath(app.Configuration);

if (!AppDomain.CurrentDomain.FriendlyName.Contains("testhost", StringComparison.OrdinalIgnoreCase) &&
    !string.Equals(app.Configuration["PrivateServer:DisableBestHttpAutoSync"], "true", StringComparison.OrdinalIgnoreCase))
{
    string? bestHttpDir = app.Configuration["PrivateServer:BestHttpCacheDir"]
        ?? BestHttpCacheSync.GetDefaultBestHttpContentDir();
    BestHttpCacheSync.Sync(
        bestHttpDir,
        Path.Combine(cacheRoot, "episode_scenes"),
        masterPath,
        app.Logger);
}

if (args.Any(a => string.Equals(a, "--sync-account", StringComparison.OrdinalIgnoreCase)))
{
    bool autoConsent = args.Any(a => string.Equals(a, "--yes", StringComparison.OrdinalIgnoreCase));
    string scenesDir = Path.Combine(cacheRoot, "episode_scenes");
    string uploadDir = Path.Combine(AppContext.BaseDirectory, "scenes_to_upload");
    string? communityUrl = app.Configuration["PrivateServer:CommunityScenesBaseUrl"];
    await AccountSceneSync.RunAsync(
        masterPath,
        scenesDir,
        uploadDir,
        () => OperatingSystem.IsWindows() ? AccountSceneSync.ReadErolabsAccessTokenFromRegistry() : null,
        autoConsent: autoConsent,
        communityScenesUrl: communityUrl);
    return;
}

app.Use(async (context, next) =>
{
    if (context.Request.Headers.TryGetValue("Origin", out var originValues))
    {
        string origin = originValues.ToString().Trim();
        if (!string.IsNullOrEmpty(origin))
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out Uri? originUri) ||
                (!string.Equals(originUri.Scheme, "http", StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(originUri.Scheme, "https", StringComparison.OrdinalIgnoreCase)) ||
                (!string.Equals(originUri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(originUri.Host, "localhost", StringComparison.OrdinalIgnoreCase)))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
        }
    }

    var sw = Stopwatch.StartNew();
    try
    {
        await next();
    }
    finally
    {
        sw.Stop();
        app.Logger.LogInformation(
            "{Method} {Path} -> {StatusCode} ({ElapsedMs}ms)",
            context.Request.Method,
            context.Request.Path.Value,
            context.Response.StatusCode,
            sw.ElapsedMilliseconds);
    }
});

app.UseWebSockets();

app.MapRealtimeEndpoints();
app.MapUiTabEndpoints();
app.MapProgressionEndpoints();
app.MapEconomyAndActivityEndpoints();
app.MapBattleMazeAndArenaEndpoints();
app.MapAuthAndBootEndpoints();
app.MapEpisodeEndpoints(cacheRoot);
app.MapChoicesUiEndpoints(masterPath, cacheRoot);
app.MapCdnProxyEndpoints(cacheRoot, masterPath);

app.Logger.LogInformation("Story Choices UI: http://127.0.0.1:5055/sandbox/choices-ui");

if (!AppDomain.CurrentDomain.FriendlyName.Contains("testhost", StringComparison.OrdinalIgnoreCase) &&
    !string.Equals(app.Configuration["PrivateServer:DisableUpdateCheck"], "true", StringComparison.OrdinalIgnoreCase))
{
    string currentVersion = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    _ = Task.Run(async () =>
    {
        UpdateChecker.UpdateCheckResult update = await UpdateChecker.CheckAsync(currentVersion);
        if (update.UpdateAvailable && update.LatestVersion is not null)
        {
            app.Logger.LogWarning(
                "[UpdateCheck] New GardenSandbox release available: {Current} -> {Latest}. Run Update_GardenSandbox.bat or visit {Url}",
                update.CurrentVersion,
                update.LatestVersion,
                update.ReleaseUrl);
        }
        else if (update.LatestVersion is not null)
        {
            app.Logger.LogInformation(
                "[UpdateCheck] Up to date ({Current}).",
                update.CurrentVersion);
        }
    });

    string? communityScenesBase = app.Configuration["PrivateServer:CommunityScenesBaseUrl"];
    if (!string.IsNullOrWhiteSpace(communityScenesBase) &&
        !string.Equals(app.Configuration["PrivateServer:VerifyScenesWithGitHub"], "false", StringComparison.OrdinalIgnoreCase))
    {
        string scenesDir = Path.Combine(Path.GetFullPath(cacheRoot), "episode_scenes");
        string manifestUrl = SceneIntegritySync.DeriveManifestUrl(communityScenesBase);
        _ = Task.Run(async () =>
        {
            try
            {
                HttpClient cdnClient = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient("CdnUpstream");
                SceneIntegritySync.SyncReport report = await SceneIntegritySync.VerifyAndRepairAsync(
                    scenesDir,
                    manifestUrl,
                    communityScenesBase,
                    cdnClient);
                if (report.Replaced > 0 || report.Failed > 0)
                {
                    app.Logger.LogInformation(
                        "[SceneIntegrity] Checked={Checked} Replaced={Replaced} Failed={Failed} SkippedLocal={Skipped}",
                        report.Checked, report.Replaced, report.Failed, report.SkippedMissing);
                }
            }
            catch (Exception ex)
            {
                app.Logger.LogWarning("[SceneIntegrity] Verification skipped: {Message}", ex.Message);
            }
        });
    }
}

app.Run();

static string ResolveMasterDataPath(IConfiguration config)
{
    string? configured = config["PrivateServer:MasterDataPath"];
    if (!string.IsNullOrWhiteSpace(configured))
    {
        return configured;
    }

    string dataPath = Path.Combine(AppContext.BaseDirectory, "data", "master_data.bin");
    if (File.Exists(dataPath))
    {
        return dataPath;
    }

    string rootPath = Path.Combine(AppContext.BaseDirectory, "master_data.bin");
    return File.Exists(rootPath) ? rootPath : dataPath;
}

public partial class Program { }

sealed class OverwriteFileLoggerProvider : ILoggerProvider
{
    private readonly StreamWriter? _writer;
    private readonly object _lock = new();

    public OverwriteFileLoggerProvider(string path)
    {
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
            _writer = new StreamWriter(fs) { AutoFlush = true };
            string ver = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "1.0.1";
            _writer.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] === PrivateServer v{ver} started ===");
        }
        catch (IOException)
        {
            _writer = null;
        }
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(categoryName, _writer, _lock);

    public void Dispose()
    {
        lock (_lock)
        {
            _writer?.Dispose();
        }
    }

    private sealed class FileLogger(string category, StreamWriter? writer, object sync) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => writer is not null && logLevel >= LogLevel.Information;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (writer is null || !IsEnabled(logLevel))
            {
                return;
            }

            string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{logLevel}] [{category}] {formatter(state, exception)}";
            if (exception is not null)
            {
                line += Environment.NewLine + exception;
            }

            lock (sync)
            {
                writer.WriteLine(line);
            }
        }
    }
}
