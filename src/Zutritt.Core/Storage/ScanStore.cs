// SPDX-License-Identifier: MIT
using System.Text.Json;
using Microsoft.Data.Sqlite;
using SQLitePCL;
using Zutritt.Core.Model;
using Zutritt.Core.Resources;

namespace Zutritt.Core.Storage;

/// <summary>
/// Speichert Läufe in einer SQLite-Datei (Standard: %LocalAppData%\Zutritt\zutritt.db).
/// Gespeicherte Läufe sind unveränderlich: <see cref="Save"/> legt immer einen neuen Lauf an, damit ein
/// abgezeichneter Stand später genau so wieder geladen werden kann. Threadsicher; Datenbankprobleme kommen
/// als <see cref="ScanStoreException"/> mit deutscher Meldung.
/// </summary>
public sealed class ScanStore : IDisposable
{
    private const string InMemory = ":memory:";

    /// <summary>
    /// Speichern wartet länger auf andere Prozesse als alles andere (30 s): <see cref="Delete"/> schreibt die Datei neu und
    /// hält so lange die Schreibsperre – bei einer sehr großen Datenbank über 30 s. Ein fertiger Scan darf daran nicht scheitern.
    /// </summary>
    private const int SaveTimeoutSeconds = 120;

    private readonly SqliteConnection _db;
    private readonly Lock _gate = new();
    private volatile bool _closing;
    private bool _disposed;

    /// <param name="databasePath">Datenbankdatei (der Ordner wird bei Bedarf angelegt) oder „:memory:“ für einen flüchtigen Speicher.</param>
    /// <exception cref="ScanStoreException">
    /// Datei nicht anlegbar, keine Zutritt-Datenbank, von einer neueren Version oder – beim Öffnen über eine Freigabe –
    /// gerade anderswo im WAL-Modus geöffnet.
    /// </exception>
    public ScanStore(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        var inMemory = databasePath == InMemory;
        DatabasePath = inMemory ? InMemory : Path.GetFullPath(databasePath);

        if (!inMemory)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new ScanStoreException(Texts.Format(Strings.Store_FolderNotCreated, DatabasePath, ex.Message), ex, ErrorCodes.DatabaseOpen);
            }
        }

        _db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            // Ohne Pool schließt Dispose die Datei wirklich; ein gepoolter Handle hielte sie gesperrt
            Pooling = false,
            DefaultTimeout = 30,
        }.ToString());
        try
        {
            _db.Open();
            var medium = inMemory ? StorageMedium.Memory
                : DatabaseLocation.IsNetworkPath(DatabasePath) ? StorageMedium.Network : StorageMedium.Local;
            Schema.Prepare(_db, DatabasePath, medium);
        }
        catch (Exception ex)
        {
            _db.Dispose();
            if (ex is SqliteException sx)
                throw new ScanStoreException(Texts.Format(Strings.Store_CannotOpen, DatabasePath, ScanStoreException.Describe(sx)), sx, ErrorCodes.DatabaseOpen);
            throw;
        }
    }

    /// <summary>
    /// Öffnet eine vorhandene Datenbank; null, wenn es die Datei nicht gibt – angelegt wird sie nicht. Ein gesperrter Ordner (das
    /// Profil eines Dienstkontos ohne Administratorrechte) ist dagegen ein Fehler: <see cref="File.Exists"/> sagt auch dort nur „nein“.
    /// </summary>
    /// <exception cref="ScanStoreException">Wie beim Konstruktor, dazu: Zugriff verweigert.</exception>
    public static ScanStore? OpenExisting(string databasePath)
    {
        try
        {
            if (File.GetAttributes(databasePath).HasFlag(FileAttributes.Directory)) return null;
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new ScanStoreException(Texts.Format(Strings.Store_CannotOpen, databasePath, Strings.Store_AccessDenied), ex, ErrorCodes.DatabaseOpen);
        }
        catch (IOException)
        {
            return null;
        }
        return new ScanStore(databasePath);
    }

    /// <summary>
    /// %LocalAppData%\Zutritt\zutritt.db – pro Benutzer, weil ein Lauf vertraulich ist (siehe DatabaseLocation).
    /// </summary>
    public static string DefaultPath => DatabaseLocation.Default;

    /// <summary>Version des Datenbankschemas, die diese Ausgabe schreibt (für das Diagnosepaket).</summary>
    public static int CurrentSchemaVersion => Schema.CurrentVersion;

    /// <summary>Voller Pfad der geöffneten Datenbank bzw. „:memory:“.</summary>
    public string DatabasePath { get; }

    /// <summary>
    /// Speichert den Lauf in einer Transaktion als neuen Eintrag und setzt danach <see cref="ScanResult.Id"/>
    /// und <see cref="FolderNode.Id"/>. Schlägt es fehl, bleibt der Lauf unverändert und nichts ist gespeichert.
    /// </summary>
    public long Save(ScanResult scan)
    {
        ArgumentNullException.ThrowIfNull(scan);
        return Run(Strings.Store_SaveFailed, ErrorCodes.DatabaseSave, () =>
        {
            var timeout = _db.DefaultTimeout;
            _db.DefaultTimeout = SaveTimeoutSeconds;
            try
            {
                var (id, folderIds) = ScanWriter.Insert(_db, scan);
                scan.Id = id;
                for (var i = 0; i < folderIds.Length; i++) scan.Folders[i].Id = folderIds[i];
                return id;
            }
            finally
            {
                _db.DefaultTimeout = timeout;
            }
        });
    }

    /// <summary>
    /// Prüft vor einem langen Scan, ob sich ein Lauf überhaupt speichern ließe: schreibt probeweise in einer
    /// Transaktion und nimmt es sofort zurück. Erkennt eine schreibgeschützte Datei, einen schreibgeschützten Ordner
    /// (Journal nicht anlegbar) und eine gerade gesperrte Datei – nicht aber einen später voll werdenden Datenträger.
    /// </summary>
    /// <exception cref="ScanStoreException">Die Datenbank ist nicht beschreibbar.</exception>
    public void CheckWritable() => Run(Strings.Store_NotWritable, ErrorCodes.DatabaseNotWritable, () =>
    {
        using var tx = _db.BeginTransaction();
        // Schreibt die Kopfseite (gleicher Wert) – braucht Schreibrecht auf Datei und Journal, ändert aber nichts
        Schema.Execute(_db, $"PRAGMA user_version = {Schema.CurrentVersion};", tx);
        tx.Rollback();
        return true;
    });

    /// <summary>Lädt einen Lauf vollständig, null wenn es ihn nicht gibt.</summary>
    public ScanResult? Load(long id) =>
        Run(Texts.Format(Strings.Store_LoadFailed, id), ErrorCodes.DatabaseRead, () => ScanReader.Load(_db, id));

    /// <summary>
    /// Nur die Einstellungen eines Laufs (Ziele, Optionen), ohne ihn ganz zu laden – für einen neuen Scan mit denselben. null,
    /// wenn es den Lauf nicht gibt.
    /// </summary>
    public ScanRequest? LoadRequest(long id) =>
        Run(Texts.Format(Strings.Store_LoadFailed, id), ErrorCodes.DatabaseRead, () => ScanReader.LoadRequest(_db, id));

    /// <summary>
    /// Alle Läufe, neueste zuerst (nach Startzeit). <see cref="ScanSummary.Folders"/> zählt die gespeicherten
    /// Ordner (Wurzeln, eigene Rechte, Fehler), <see cref="ScanSummary.FoldersVisited"/> alle geprüften.
    /// </summary>
    public IReadOnlyList<ScanSummary> List() =>
        Run(Strings.Store_ListFailed, ErrorCodes.DatabaseRead, () => ScanReader.List(_db));

    /// <summary>
    /// Der letzte Lauf vor <paramref name="scan"/> mit denselben Zielen, für den Vergleich: gleiche Zielmenge
    /// (Reihenfolge, Groß/Klein und abschließendes „\“ egal), früher gestartet, nicht der Lauf selbst. Hängen
    /// die Ziele vom Rechner ab („.“, lokale Pfade, \\localhost), zählt nur ein Lauf desselben Rechners. Unter
    /// diesen hat ein Lauf mit denselben Einstellungen (Dateien, Tiefe, administrative Freigaben, Gruppen, ZT06-Ebene)
    /// Vorrang – ein zwischendurch flach gestarteter Lauf verdrängt so nicht den letzten vollständigen. Ein Lauf, der gar nichts
    /// prüfen konnte (Server aus), zählt nur, wenn es keinen anderen gibt: Danach wäre sonst jeder Befund „neu“.
    /// </summary>
    public ScanSummary? FindPrevious(ScanResult scan)
    {
        ArgumentNullException.ThrowIfNull(scan);
        var targets = scan.Request?.Targets;
        var key = TargetSet.Key(targets);
        var legacy = TargetSet.LegacyKeys(targets);
        var machine = TargetSet.DependsOnMachine(targets) ? scan.Machine ?? "" : null;
        return Run(Strings.Store_FindPreviousFailed, ErrorCodes.DatabaseRead,
            () => ScanReader.FindPrevious(_db, key, legacy, scan.StartedAt.UtcTicks, scan.Id, machine, scan.Request));
    }

    /// <summary>
    /// Löscht einen Lauf mit allem, was dazugehört, und zwar endgültig: Danach steht nichts mehr davon in der Datei oder der
    /// -wal-Datei. Dafür wird die Datei neu geschrieben, das dauert bei einer großen Datenbank einen Moment. Unbekannte
    /// Nummern werden ignoriert.
    /// </summary>
    public void Delete(long id) => Delete([id]);

    /// <summary>
    /// Löscht mehrere Läufe wie <see cref="Delete(long)"/>, aber alle oder keinen, und schreibt die Datei nur einmal neu.
    /// </summary>
    public void Delete(IReadOnlyCollection<long> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var action = Texts.Format(ids.Count == 1 ? Strings.Store_DeleteFailed : Strings.Store_DeleteManyFailed, string.Join(", ", ids));
        Run(action, ErrorCodes.DatabaseDelete, () => DeleteRuns(_ => ids));
    }

    /// <summary>
    /// Behält von den Läufen mit denselben Zielen wie <paramref name="scan"/> die neuesten <paramref name="keep"/> und löscht die
    /// älteren wie <see cref="Delete(long)"/>. Dieselben Ziele heißt dasselbe wie bei <see cref="FindPrevious"/>, die
    /// Einstellungen spielen keine Rolle. <paramref name="scan"/> selbst zählt mit und bleibt immer stehen, ebenso alles, was
    /// später begonnen hat. Läufe, die gar nichts prüfen konnten (Server aus), zählen nicht mit: Sonst verdrängten ein paar
    /// Ausfälle hintereinander den letzten brauchbaren Stand.
    /// </summary>
    /// <returns>Zahl der gelöschten und der übrigen Läufe mit diesen Zielen.</returns>
    public (int Deleted, int Kept) Prune(ScanResult scan, int keep)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentOutOfRangeException.ThrowIfLessThan(keep, 1);
        if (scan.Id <= 0) throw new ArgumentException("Der Lauf ist nicht gespeichert.", nameof(scan));
        var targets = scan.Request?.Targets;
        var machine = TargetSet.DependsOnMachine(targets) ? scan.Machine ?? "" : null;
        int total = 0;
        int deleted = Run(Strings.Store_PruneFailed, ErrorCodes.DatabaseDelete, () => DeleteRuns(tx =>
        {
            var runs = ScanReader.SameTargets(_db, tx, TargetSet.Key(targets), TargetSet.LegacyKeys(targets), machine);
            total = runs.Count;
            var old = new List<long>();
            int kept = 0;
            foreach (var run in runs)
            {
                bool isNew = run.Id == scan.Id;
                if (kept >= keep && !isNew && run.StartedUtc <= scan.StartedAt.UtcTicks) old.Add(run.Id);
                else if (isNew || run.Checked) kept++;
            }
            return old;
        }));
        return (deleted, total - deleted);
    }

    /// <summary>
    /// Löscht in einer Transaktion, was <paramref name="choose"/> darin auswählt, und räumt danach einmal auf. Gibt die Zahl der
    /// wirklich gelöschten Läufe zurück.
    /// </summary>
    private int DeleteRuns(Func<SqliteTransaction, IReadOnlyCollection<long>> choose)
    {
        int deleted = 0;
        using (var tx = _db.BeginTransaction())
        {
            var ids = choose(tx);
            using var cmd = _db.CreateCommand();
            cmd.Transaction = tx;
            // Kinder zuerst und ausdrücklich: schneller als die Kaskade Zeile für Zeile
            cmd.CommandText = """
                DELETE FROM ace WHERE folder_id IN (SELECT id FROM folder WHERE scan_id = $id);
                DELETE FROM folder WHERE scan_id = $id;
                DELETE FROM share_ace WHERE share_id IN (SELECT id FROM share WHERE scan_id = $id);
                DELETE FROM share WHERE scan_id = $id;
                DELETE FROM member WHERE scan_id = $id;
                DELETE FROM principal WHERE scan_id = $id;
                DELETE FROM finding WHERE scan_id = $id;
                DELETE FROM error WHERE scan_id = $id;
                DELETE FROM scan WHERE id = $id;
                """;
            var parameter = cmd.Parameters.Add("$id", SqliteType.Integer);
            foreach (var id in ids)
            {
                parameter.Value = id;
                if (cmd.ExecuteNonQuery() > 0) deleted++;
            }
            tx.Commit();
        }

        if (deleted > 0) RemoveTraces();
        return deleted;
    }

    /// <summary>
    /// Räumt nach dem Löschen die Reste aus der Datei. Gelöscht und überschrieben (secure_delete, siehe
    /// <see cref="Schema.Prepare"/>) ist da schon – Fehler hier sind deshalb egal.
    /// </summary>
    private void RemoveTraces()
    {
        // secure_delete allein reicht nicht: Beim Umordnen der Seiten lässt SQLite Kopien von Zeilen stehen, die beim
        // Löschen niemand mehr findet, und Zutritt bis 1.0.0 hat gar nicht überschrieben. VACUUM schreibt die Datei ohne
        // solche Lücken neu und gibt den freien Platz zurück. Schließt das Fenster währenddessen, bricht es ab.
        raw.sqlite3_progress_handler(_db.Handle, 1000, _ => _closing ? 1 : 0, null);
        bool rewritten;
        try
        {
            rewritten = TryMaintain("VACUUM;");
        }
        finally
        {
            raw.sqlite3_progress_handler(_db.Handle, 0, null, null);
        }
        // Zu wenig Platz oder gerade belegt: wenigstens die freien Seiten zurückgeben, sonst schrumpft die Datei nie
        if (!rewritten) TryMaintain("PRAGMA incremental_vacuum;");
        // Die -wal-Datei enthält noch die früheren Fassungen der Seiten. Liest gerade ein anderer Prozess, bleibt sie stehen,
        // bis der letzte die Datenbank schließt.
        TryMaintain("PRAGMA wal_checkpoint(TRUNCATE);");
    }

    /// <summary>Pflege, die scheitern darf. Wartet höchstens kurz auf andere Prozesse; die Dauer selbst ist nicht begrenzt.</summary>
    private bool TryMaintain(string sql)
    {
        try
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandTimeout = 5;
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
            return true;
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        _closing = true;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                // Nur Pflege: hält ein anderer Prozess gerade die Schreibsperre (z. B. die Befehlszeile speichert
                // einen großen Lauf), nicht bis zum Standard-Timeout von 30 s warten – das Fenster hinge beim Schließen.
                using var cmd = _db.CreateCommand();
                cmd.CommandTimeout = 1;
                cmd.CommandText = "PRAGMA optimize;";
                cmd.ExecuteNonQuery();
            }
            catch (SqliteException) { }
            // Beim Schließen der letzten Verbindung überträgt SQLite die -wal-Datei und löscht sie
            SqliteConnection.ClearPool(_db);
            _db.Dispose();
        }
    }

    /// <summary>Nur für Tests: Pragmas und Zeilen direkt prüfen.</summary>
    internal SqliteConnection Connection => _db;

    private T Run<T>(string action, string errorCode, Func<T> work)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            try
            {
                return work();
            }
            catch (SqliteException ex)
            {
                throw new ScanStoreException($"{action} {ScanStoreException.Describe(ex)}", ex, errorCode);
            }
            catch (Exception ex) when (ex is JsonException or FormatException or InvalidDataException or InvalidCastException
                                           or OverflowException or KeyNotFoundException or NotSupportedException)
            {
                throw new ScanStoreException(Texts.Format(Strings.Store_InvalidData, action, DatabasePath, ex.Message), ex, ErrorCodes.DatabaseInvalid);
            }
        }
    }
}
