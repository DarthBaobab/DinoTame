using System.Globalization;
using DinoTame.Core;
using Microsoft.Data.Sqlite;

namespace DinoTame.Storage;

public sealed class DatabaseBackups
{
    private readonly string file, folder;
    private readonly int interval, keep;
    private readonly TimeProvider clock;
    private readonly object gate = new();
    private string? error;
    private const string Stamp = "yyyyMMdd'T'HHmmssfffffff'Z'";

    public DatabaseBackups(string databaseFile, string directory, int intervalMinutes = 60, int keepAutomatic = 48,
        TimeProvider? time = null)
    {
        if (intervalMinutes is < 1 or > 10080 || keepAutomatic is < 1 or > 1000)
            throw new ArgumentOutOfRangeException(nameof(intervalMinutes), "Backup-Intervall 1–10080 Minuten, Anzahl 1–1000.");
        file = Path.GetFullPath(databaseFile);
        folder = Path.GetFullPath(directory);
        interval = intervalMinutes;
        keep = keepAutomatic;
        clock = time ?? TimeProvider.System;
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = mode, Pooling = false, DefaultTimeout = 5
        }.ToString());
        try { db.Open(); return db; }
        catch { db.Dispose(); throw; }
    }

    public void BeforeMigration()
    {
        if (!File.Exists(file) || new FileInfo(file).Length == 0) return;
        using var db = Open(file, SqliteOpenMode.ReadOnly);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "PRAGMA user_version";
        if ((long)cmd.ExecuteScalar()! < DinoTameDatabase.CurrentVersion)
            lock (gate) Create("upgrade");
    }

    private BackupInfo[] Files()
    {
        if (!Directory.Exists(folder)) return [];
        var files = new List<BackupInfo>();
        foreach (var f in new DirectoryInfo(folder).EnumerateFiles("dinotame-*.db"))
        {
            var parts = Path.GetFileNameWithoutExtension(f.Name).Split('-');
            if (parts.Length != 4 || parts[0] != "dinotame" || parts[1] is not ("auto" or "manual" or "upgrade")
                || !Guid.TryParseExact(parts[3],"N",out _) || f.Attributes.HasFlag(FileAttributes.ReparsePoint)
                || !DateTimeOffset.TryParseExact(parts[2],Stamp,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out var created))
                continue;
            files.Add(new(f.Name, parts[1], created, f.Length));
        }
        return files.OrderByDescending(f => f.Created).ToArray();
    }

    private void Create(string kind)
    {
        Directory.CreateDirectory(folder);
        string stamp = clock.GetUtcNow().ToString(Stamp, CultureInfo.InvariantCulture);
        string path = Path.Combine(folder, $"dinotame-{kind}-{stamp}-{Guid.NewGuid():N}.db");
        string tmp = path + ".partial";
        try
        {
            using (var source = Open(file, SqliteOpenMode.ReadOnly))
            using (var copy = Open(tmp, SqliteOpenMode.ReadWriteCreate))
            {
                source.BackupDatabase(copy);
                using var check = copy.CreateCommand();
                check.CommandText = "PRAGMA integrity_check";
                if (check.ExecuteScalar() as string != "ok") throw new InvalidDataException("SQLite-Integritätsprüfung fehlgeschlagen.");
                check.CommandText = "PRAGMA foreign_key_check";
                if (check.ExecuteScalar() != null) throw new InvalidDataException("Ungültige Datenbankverknüpfungen.");
            }
            File.Move(tmp, path);
        }
        finally { File.Delete(tmp); }
    }

    public BackupStatus Status()
    {
        lock (gate) return new(folder, interval, keep, error, Files());
    }

    public BackupStatus Manual()
    {
        lock (gate)
        {
            Create("manual");
            return Status();
        }
    }

    public void RunIfDue()
    {
        lock (gate)
        {
            try
            {
                var now = clock.GetUtcNow();
                var last = Files().FirstOrDefault(f => f.Kind == "auto" && f.Created <= now && f.Bytes > 0);
                bool due = last == null || now - last.Created >= TimeSpan.FromMinutes(interval);
                if (due) Create("auto");
                if (error != null || due)
                {
                    var completed = clock.GetUtcNow();
                    foreach (var old in Files().Where(f => f.Kind == "auto" && f.Created <= completed && f.Bytes > 0).Skip(keep))
                        File.Delete(Path.Combine(folder,old.Name));
                }
                error = null;
            }
            catch
            {
                error = "Automatische Sicherung oder Bereinigung fehlgeschlagen. Speicherplatz und Schreibrechte prüfen.";
                throw;
            }
        }
    }
}
