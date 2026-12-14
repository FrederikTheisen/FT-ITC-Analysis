using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;

namespace AnalysisITC.Web;

internal sealed class DesktopUsageOptions
{
    public bool Enabled { get; set; }
    public string DatabasePath { get; set; } = "/var/lib/ftitc-web/desktop-usage.db";
}

internal static class DesktopUsageEndpoint
{
    const int MaxBodyBytes = 512;
    sealed record Launch(Guid InstallationId, string Platform, string Version);
    static readonly JsonSerializerOptions LaunchJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true
    };

    public static async Task<IResult> ReceiveAsync(HttpRequest request, DesktopUsageStore store,
        ILogger<DesktopUsageStore> logger, CancellationToken cancellationToken)
    {
        if (!request.HasJsonContentType()) return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        if (request.ContentLength > MaxBodyBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        // Enforce the same limit on chunked requests before parsing or touching storage.
        var body = new byte[MaxBodyBytes + 1];
        var length = await request.Body.ReadAtLeastAsync(body, body.Length, throwOnEndOfStream: false, cancellationToken);
        if (length > MaxBodyBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        try
        {
            var launch = JsonSerializer.Deserialize<Launch>(body.AsSpan(0, length), LaunchJson);
            if (launch == null || launch.InstallationId == Guid.Empty ||
                launch.Platform is not ("macos-native" or "macos-avalonia" or "windows-avalonia" or "linux-avalonia") ||
                !Version.TryParse(launch.Version, out var version) || version.Build < 0 ||
                version.Revision >= 0 || version.ToString() != launch.Version)
                return Results.BadRequest();

            store.RecordLaunch(launch.InstallationId, launch.Platform, launch.Version);
            return Results.NoContent();
        }
        catch (JsonException)
        {
            return Results.BadRequest();
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            logger.LogWarning("Desktop usage storage unavailable ({FailureType}).", ex.GetType().Name);
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }
}

internal sealed class DesktopUsageFinalizer(DesktopUsageStore store, TimeProvider clock,
    ILogger<DesktopUsageFinalizer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Check at startup and across date boundaries even when nobody launches the app.
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15), clock);
        do
        {
            try { store.FinalizePeriods(); }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                logger.LogWarning("Could not finalize desktop usage ({FailureType}).", ex.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
