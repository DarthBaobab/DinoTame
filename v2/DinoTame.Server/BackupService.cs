using DinoTame.Storage;
using Microsoft.Data.Sqlite;

namespace DinoTame.Server;

internal sealed class BackupService(DatabaseBackups backups, ILogger<BackupService> logger) : BackgroundService
{
    private static bool BackupError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or SqliteException or InvalidDataException;

    public static IResult Status(DatabaseBackups store, bool create)
    {
        try { return Results.Ok(create ? store.Manual() : store.Status()); }
        catch (Exception ex) when (BackupError(ex))
        {
            return Results.Problem(statusCode: 503, detail: "Backup nicht verfügbar. Ordner, freien Speicher und Rechte prüfen.");
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try { backups.RunIfDue(); }
            catch (Exception ex) when (BackupError(ex))
            {
                logger.LogError(ex,"Automatisches Datenbank-Backup fehlgeschlagen.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
