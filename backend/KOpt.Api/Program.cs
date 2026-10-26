using KOpt.Api.Endpoints;
using KOpt.Api.Diagnostics;
using KOpt.Api.Middleware;
using KOpt.Api.Services;
using Microsoft.AspNetCore.Routing;

var builder = WebApplication.CreateBuilder(args);

// Bind only to localhost
var apiPort = builder.Configuration.GetValue<int?>("KOpt:ApiPort") ?? 8787;
if (apiPort is < 1 or > 65535)
{
    throw new InvalidOperationException("KOpt:ApiPort must be between 1 and 65535.");
}
builder.WebHost.UseUrls($"http://127.0.0.1:{apiPort}");

// Structured logging
builder.Logging.ClearProviders();
builder.Logging.AddProvider(new KOptDiagnosticLoggerProvider());

// JSON malformado e falhas de binding deixam de responder 400 sem corpo: a exceção
// sobe para o ErrorHandlingMiddleware e vira o payload de erro padronizado.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);

// Register services
builder.Services.AddSingleton<IHardwareReader, HardwareReader>();
builder.Services.AddSingleton<UpgradeAssessmentService>();
builder.Services.AddSingleton<ICpuUsageSampler, WindowsCpuUsageSampler>();
builder.Services.AddSingleton<IGpuTelemetrySource, WindowsGpuTelemetrySource>();
builder.Services.AddSingleton<INvidiaGpuTelemetryApi, WindowsNvidiaGpuTelemetryApi>();
builder.Services.AddSingleton<IGpuVendorTelemetrySource, NvidiaGpuTelemetrySource>();
builder.Services.AddSingleton<IFrameTimeTelemetrySource, WindowsFrameTimeTelemetrySource>();
builder.Services.AddSingleton<TelemetryService>();
builder.Services.AddSingleton<ITelemetryService>(sp => sp.GetRequiredService<TelemetryService>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<TelemetryService>());

// Preferências: arquivo JSON local do usuário
builder.Services.AddSingleton<IPreferencesStore>(sp =>
    new JsonFilePreferencesStore(
        sp.GetRequiredService<ILogger<JsonFilePreferencesStore>>(),
        ResolvePreferencesFilePath(sp.GetRequiredService<IConfiguration>())));
builder.Services.AddSingleton<IPreferencesService, PreferencesService>();

builder.Services.AddSingleton<IEulaConsentStore>(sp =>
    new JsonFileEulaConsentStore(
        sp.GetRequiredService<ILogger<JsonFileEulaConsentStore>>(),
        ResolveEulaConsentFilePath(sp.GetRequiredService<IConfiguration>())));

// System tweaks use a separate durable journal; the existing process-state.json
// array format remains untouched for backward compatibility.
builder.Services.AddSingleton<IWindowsTweakAdapter, WindowsTweakAdapter>();
builder.Services.AddSingleton<IOriginalTweakSnapshotStore>(_ =>
{
    var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    if (string.IsNullOrWhiteSpace(localAppData))
        throw new InvalidOperationException("O caminho LocalAppData é necessário para preservar as configurações originais fora da pasta de instalação.");

    var directory = Path.Combine(localAppData, "KOpt", "OriginalSettings");
    return new JsonFileOriginalTweakSnapshotStore(Path.Combine(directory, "original-settings.json"));
});
builder.Services.AddSingleton<IWindowsTweakJournal>(_ =>
{
    var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    var directory = string.IsNullOrWhiteSpace(localAppData)
        ? Path.Combine(AppContext.BaseDirectory, "AppData")
        : Path.Combine(localAppData, "KOpt");
    return new JsonFileWindowsTweakJournal(Path.Combine(directory, "tweak-state.json"));
});
builder.Services.AddSingleton<IWindowsTweakManager, WindowsTweakManager>();
builder.Services.AddSingleton<IExperimentalTweakRunStateStore, JsonFileExperimentalTweakRunStateStore>();
builder.Services.AddHostedService<ExperimentalTweakRecoveryService>();

// Modo Jogo: ações limitadas ao processo do jogo e recuperação por diário persistente.
builder.Services.AddSingleton<IProcessSnapshotProvider, WindowsProcessSnapshotProvider>();
builder.Services.AddSingleton<IProcessStateJournal>(_ =>
{
    var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    var directory = string.IsNullOrWhiteSpace(localAppData)
        ? Path.Combine(AppContext.BaseDirectory, "AppData")
        : Path.Combine(localAppData, "KOpt");
    return new JsonFileProcessStateJournal(Path.Combine(directory, "process-state.json"));
});
builder.Services.AddSingleton<IProcessActionManager, ProcessActionManager>();
builder.Services.AddSingleton<IGlobalTimerResolutionService, GlobalTimerResolutionService>();
builder.Services.AddSingleton<GameSessionMonitorOptions>(GameSessionMonitorOptions.Default);
builder.Services.AddSingleton<GameSessionMonitor>();
builder.Services.AddSingleton<IGameSessionMonitor>(sp => sp.GetRequiredService<GameSessionMonitor>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<GameSessionMonitor>());

// CORS restricted to front-end origins used during development
builder.Services.AddCors(options =>
{
    options.AddPolicy("FrontendDev", policy =>
    {
        var origins = new List<string> { "https://appassets.kopt.local" };
        if (builder.Environment.IsDevelopment())
        {
            origins.AddRange(new[]
            {
                "http://127.0.0.1:5500",
                "http://localhost:5500",
                "http://127.0.0.1:3000",
                "http://localhost:3000"
            });
        }

        policy.WithOrigins(origins.ToArray())
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

var app = builder.Build();

// Global error handler
app.UseMiddleware<ErrorHandlingMiddleware>();

app.UseCors("FrontendDev");

// Map API routes (Health, Hardware, Telemetry, Processes, Preferences, GameMode)
app.MapContractEndpoints();

app.Logger.LogInformation("K-OPT backend listening on http://127.0.0.1:{Port}", apiPort);
app.Logger.LogInformation("Preferences file: {Path}", ResolvePreferencesFilePath(app.Configuration));

app.Run();

static string ResolvePreferencesFilePath(IConfiguration configuration)
{
    var configured = configuration["KOpt:PreferencesFilePath"];
    if (!string.IsNullOrWhiteSpace(configured))
    {
        return Path.GetFullPath(configured.Trim());
    }

    return Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "KOpt",
        "preferences.json");
}

static string ResolveEulaConsentFilePath(IConfiguration configuration)
{
    var configured = configuration["KOpt:EulaConsentFilePath"];
    if (!string.IsNullOrWhiteSpace(configured))
    {
        return Path.GetFullPath(configured.Trim());
    }

    return Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "KOpt",
        "eula-consent.json");
}
