// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Text;
using Zutritt.Core.Model;
using Zutritt.Core.Storage;
using Zutritt.Tests.TestSupport;

namespace Zutritt.Tests.Storage;

public sealed class ScanStoreFileTests
{
    [Fact]
    public void Neue_Datei_bekommt_Schema_Version_Kennung_WAL_und_Fremdschluessel()
    {
        using var db = new TestDb();
        using var store = db.Open();
        var c = store.Connection;

        Assert.Equal(Schema.CurrentVersion, TestDb.Scalar(c, "PRAGMA user_version;"));
        Assert.Equal(2, Schema.CurrentVersion);
        Assert.Equal(0x5A545254, TestDb.Scalar(c, "PRAGMA application_id;"));
        Assert.Equal("wal", TestDb.Text(c, "PRAGMA journal_mode;"));
        Assert.Equal(1, TestDb.Scalar(c, "PRAGMA foreign_keys;"));
        Assert.Equal(2, TestDb.Scalar(c, "PRAGMA auto_vacuum;"));  // INCREMENTAL
        Assert.Equal(1, TestDb.Scalar(c, "PRAGMA secure_delete;"));
        Assert.Equal(db.File, store.DatabasePath);

        string[] tables = ["scan", "share", "share_ace", "folder", "ace", "principal", "member", "finding", "error"];
        foreach (var t in tables)
            Assert.Equal(1, TestDb.Scalar(c, $"SELECT count(*) FROM sqlite_schema WHERE type = 'table' AND name = '{t}';"));
        string[] indexes = ["ix_scan_started", "ix_scan_targets", "ix_share_scan", "ix_folder_scan", "ix_folder_path"];
        foreach (var i in indexes)
            Assert.Equal(1, TestDb.Scalar(c, $"SELECT count(*) FROM sqlite_schema WHERE type = 'index' AND name = '{i}';"));
    }

    [Fact]
    public void Fremdschluessel_sind_wirksam()
    {
        using var db = new TestDb();
        using var store = db.Open();

        var ex = Assert.ThrowsAny<Exception>(() => TestDb.Execute(store.Connection, "INSERT INTO ace (folder_id, ord, sid, rights, is_deny, is_inherited, inheritance, propagation) VALUES (999, 0, 'S-1-1-0', 1, 0, 0, 0, 0);"));
        Assert.Contains("FOREIGN KEY", ex.Message);
    }

    [Fact]
    public void Laden_nutzt_die_Indizes()
    {
        using var db = new TestDb();
        using var store = db.Open();
        store.Save(SampleScan.Create());

        // Bei 100 Läufen à 20.000 Ordner wäre ein vollständiger Tabellendurchlauf je Laden spürbar
        var folderPlan = Plan(store, "SELECT id FROM folder WHERE scan_id = 1 ORDER BY ord;");
        Assert.Contains("ix_folder_scan", folderPlan);
        var acePlan = Plan(store, "SELECT a.sid FROM ace a JOIN folder f ON f.id = a.folder_id WHERE f.scan_id = 1 ORDER BY a.folder_id, a.ord;");
        Assert.Contains("ix_folder_scan", acePlan);
        Assert.DoesNotContain("SCAN a", acePlan);
        var previousPlan = Plan(store, "SELECT id FROM scan WHERE targets_key = 'X' AND started_utc < 5 ORDER BY started_utc DESC LIMIT 1;");
        Assert.Contains("ix_scan_targets", previousPlan);
    }

    [Fact]
    public void Datei_ist_nach_Dispose_loeschbar_und_ohne_WAL_Reste()
    {
        using var db = new TestDb();
        var store = db.Open();
        store.Save(StorageScans.SampleWithFindings());
        store.Load(1);
        store.List();

        store.Dispose();
        store.Dispose();  // doppelt ist harmlos

        Assert.False(File.Exists(db.File + "-wal"), "-wal-Datei nach dem Schließen übrig");
        Assert.False(File.Exists(db.File + "-shm"), "-shm-Datei nach dem Schließen übrig");
        File.Delete(db.File);
        Assert.False(File.Exists(db.File));
    }

    [Fact]
    public void Nach_Dispose_gibt_es_ObjectDisposedException()
    {
        using var db = new TestDb();
        var store = db.Open();
        store.Dispose();

        Assert.Throws<ObjectDisposedException>(() => store.Save(SampleScan.Create()));
        Assert.Throws<ObjectDisposedException>(() => store.Load(1));
        Assert.Throws<ObjectDisposedException>(() => store.List());
        Assert.Throws<ObjectDisposedException>(() => store.FindPrevious(SampleScan.Create()));
        Assert.Throws<ObjectDisposedException>(() => store.Delete(1));
    }

    [Fact]
    public void Ordner_der_Datenbank_wird_angelegt()
    {
        using var db = new TestDb();
        var path = Path.Combine(db.Folder, "a", "b", "c", "zutritt.db");

        using (var store = new ScanStore(path)) store.Save(SampleScan.Create());

        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Nur_eine_vorhandene_Datenbank_oeffnen_legt_nichts_an()
    {
        using var db = new TestDb();
        foreach (var path in new[] { db.File, Path.Combine(db.Folder, "neu", "zutritt.db"), db.Folder })
            Assert.Null(ScanStore.OpenExisting(path));
        Assert.Empty(Directory.GetFileSystemEntries(db.Folder));

        using (var store = db.Open()) store.Save(SampleScan.Create());
        using var existing = ScanStore.OpenExisting(db.File);
        Assert.Single(existing!.List());
    }

    [Fact]
    public void Relativer_Pfad_wird_zum_vollen_Pfad()
    {
        using var db = new TestDb();
        var relative = Path.GetRelativePath(Environment.CurrentDirectory, db.File);

        using var store = new ScanStore(relative);

        Assert.Equal(db.File, store.DatabasePath);
    }

    [Fact]
    public void Leerer_Pfad_ist_ein_Argumentfehler()
    {
        Assert.ThrowsAny<ArgumentException>(() => new ScanStore(""));
        Assert.ThrowsAny<ArgumentException>(() => new ScanStore("  "));
        Assert.ThrowsAny<ArgumentNullException>(() => new ScanStore(null!));
    }

    [Fact]
    public void Keine_SQLite_Datei_wird_abgelehnt_und_nicht_veraendert()
    {
        using var db = new TestDb();
        const string content = "Das ist ein Bericht, keine Datenbank. Lorem ipsum dolor sit amet, consectetur adipiscing elit, sed do eiusmod tempor.";
        File.WriteAllText(db.File, content);

        var ex = Assert.Throws<ScanStoreException>(db.Open);

        Assert.Contains("keine SQLite-Datenbank", ex.Message);
        Assert.Contains(db.File, ex.Message);
        Assert.Equal(content, File.ReadAllText(db.File));
        File.Delete(db.File);  // nicht gesperrt
    }

    [Fact]
    public void Fremde_SQLite_Datenbank_wird_abgelehnt_und_nicht_veraendert()
    {
        using var db = new TestDb();
        using (var raw = TestDb.Raw(db.File))
        {
            TestDb.Execute(raw, "CREATE TABLE kunden (id INTEGER PRIMARY KEY, name TEXT); INSERT INTO kunden (name) VALUES ('Muster');");
        }

        var ex = Assert.Throws<ScanStoreException>(db.Open);

        Assert.Contains("keine Zutritt-Datenbank", ex.Message);
        using (var raw = TestDb.Raw(db.File))
        {
            Assert.Equal(0, TestDb.Scalar(raw, "SELECT count(*) FROM sqlite_schema WHERE name = 'scan';"));
            Assert.Equal(0, TestDb.Scalar(raw, "PRAGMA user_version;"));
            Assert.Equal("delete", TestDb.Text(raw, "PRAGMA journal_mode;"));
            Assert.Equal(1, TestDb.Scalar(raw, "SELECT count(*) FROM kunden;"));
        }
        File.Delete(db.File);
    }

    [Fact]
    public void Datenbank_einer_neueren_Version_wird_abgelehnt()
    {
        using var db = new TestDb();
        using (var store = db.Open()) store.Save(SampleScan.Create());
        using (var raw = TestDb.Raw(db.File)) TestDb.Execute(raw, "PRAGMA user_version = 99;");

        var ex = Assert.Throws<ScanStoreException>(db.Open);

        Assert.Contains("neueren Zutritt-Version", ex.Message);
        Assert.Contains("99", ex.Message);
        using (var raw = TestDb.Raw(db.File)) Assert.Equal(99, TestDb.Scalar(raw, "PRAGMA user_version;"));
        File.Delete(db.File);
    }

    [Fact]
    public void Datenbank_mit_Schema_1_wird_migriert_und_alte_Laeufe_bleiben_lesbar()
    {
        using var db = new TestDb();
        var old = SampleScan.Create();
        using (var store = db.Open()) store.Save(old);
        // Stand von Schema 1 nachbauen: ohne die Spalte für „Vererbung weicht ab“
        using (var raw = TestDb.Raw(db.File))
        {
            TestDb.Execute(raw, "ALTER TABLE folder DROP COLUMN inheritance_differs; PRAGMA user_version = 1;");
            Assert.Equal(0, TestDb.Scalar(raw, "SELECT count(*) FROM pragma_table_info('folder') WHERE name = 'inheritance_differs';"));
        }

        using (var store = db.Open())
        {
            Assert.Equal(2, TestDb.Scalar(store.Connection, "PRAGMA user_version;"));
            var loaded = store.Load(old.Id)!;
            Assert.All(loaded.Folders, f => Assert.False(f.InheritanceDiffers));
            Assert.Equal(old.Folders.Count, loaded.Folders.Count);

            // Neue Läufe speichern das Kennzeichen
            var scan = SampleScan.Create();
            scan.Folders[1].InheritanceDiffers = true;
            var id = store.Save(scan);
            Assert.Equal([false, true], store.Load(id)!.Folders.Take(2).Select(f => f.InheritanceDiffers));
            Assert.Equal(2, store.List().Count);
        }
        File.Delete(db.File);
    }

    [Fact]
    public void Leere_Datei_wird_als_neue_Datenbank_eingerichtet()
    {
        using var db = new TestDb();
        File.WriteAllBytes(db.File, []);

        using var store = db.Open();

        Assert.Equal(Schema.CurrentVersion, TestDb.Scalar(store.Connection, "PRAGMA user_version;"));
        Assert.True(store.Save(SampleScan.Create()) > 0);
    }

    [Fact]
    public void Fehlgeschlagenes_Speichern_hinterlaesst_nichts_und_aendert_den_Lauf_nicht()
    {
        using var db = new TestDb();
        using var store = db.Open();
        // Fehler erst bei der letzten Tabelle: alles davor muss mit zurückgerollt werden
        TestDb.Execute(store.Connection, "CREATE TRIGGER zt_test_fehler BEFORE INSERT ON error BEGIN SELECT RAISE(ABORT, 'Testfehler'); END;");
        var scan = SampleScan.Create();

        var ex = Assert.Throws<ScanStoreException>(() => store.Save(scan));

        Assert.StartsWith("Der Lauf konnte nicht gespeichert werden.", ex.Message);
        Assert.Equal(0, scan.Id);
        Assert.All(scan.Folders, f => Assert.Equal(0, f.Id));
        foreach (var t in new[] { "scan", "share", "share_ace", "folder", "ace", "principal", "member", "finding", "error" })
            Assert.Equal(0, TestDb.Scalar(store.Connection, $"SELECT count(*) FROM {t};"));

        TestDb.Execute(store.Connection, "DROP TRIGGER zt_test_fehler;");
        Assert.True(store.Save(scan) > 0);
    }

    [Fact]
    public async Task Gleichzeitige_Zugriffe_aus_mehreren_Threads()
    {
        using var db = new TestDb();
        using var store = db.Open();
        var t0 = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var tasks = Enumerable.Range(0, 4).Select(w => Task.Run(() =>
        {
            var ids = new List<long>();
            for (var i = 0; i < 5; i++)
            {
                var scan = StorageScans.SampleWithFindings(t0.AddMinutes(w * 10 + i));
                ids.Add(store.Save(scan));
                DeepAssert.Equal(scan, store.Load(scan.Id));
                store.List();
                store.FindPrevious(scan);
            }
            return ids;
        })).ToArray();
        var results = await Task.WhenAll(tasks);

        var all = results.SelectMany(ids => ids).ToList();
        Assert.Equal(20, all.Distinct().Count());
        Assert.Equal(20, store.List().Count);
    }

    [Fact]
    public void Zwei_Instanzen_auf_derselben_Datei_sehen_sich_gegenseitig()
    {
        using var db = new TestDb();
        using var a = db.Open();
        using var b = db.Open();

        var scan = StorageScans.Edge();
        var id = a.Save(scan);
        DeepAssert.Equal(scan, b.Load(id));

        var later = SampleScan.Create(scan.StartedAt.AddDays(1));
        later.Request = later.Request with { Targets = scan.Request.Targets };
        later.Machine = scan.Machine;
        b.Save(later);
        Assert.Equal(id, a.FindPrevious(later)?.Id);

        a.Delete(id);
        Assert.Null(b.Load(id));
        Assert.Single(b.List());
    }

    [WindowsFact("Dateisperren gelten nur unter Windows verbindlich")]
    public void Gesperrte_Datei_meldet_sich_auf_Deutsch()
    {
        using var db = new TestDb();
        using (var store = db.Open()) store.Save(SampleScan.Create());
        // Ein anderer Prozess hält die Datei exklusiv offen (z. B. Virenscanner, Sicherung)
        using var blocker = new FileStream(db.File, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var ex = Assert.Throws<ScanStoreException>(db.Open);

        Assert.Contains(db.File, ex.Message);
        Assert.Contains("gesperrt", ex.Message);
        Assert.IsType<Microsoft.Data.Sqlite.SqliteException>(ex.InnerException);
    }

    [Fact]
    public void Dispose_wartet_nicht_auf_die_Schreibsperre_eines_anderen_Prozesses()
    {
        using var db = new TestDb();
        var store = db.Open();
        // Genug Daten und Abfragen, dass PRAGMA optimize beim Schließen analysieren will und dafür schreiben muss
        store.Save(StorageScans.Large(folders: 2_000, acesPerFolder: 5));
        store.Load(1);
        store.List();
        store.FindPrevious(SampleScan.Create());

        using var other = TestDb.Raw(db.File);
        TestDb.Execute(other, "BEGIN IMMEDIATE; INSERT INTO error (scan_id, ord, path, message) VALUES (1, 999, 'x', 'y');");
        var sw = Stopwatch.StartNew();
        store.Dispose();
        sw.Stop();
        TestDb.Execute(other, "ROLLBACK;");

        // Vorher 30 s (Standard-Timeout); jetzt etwa 1 s – das Budget lässt Luft für einen ausgelasteten Rechner
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"Dispose dauerte {sw.Elapsed}");
        Assert.Equal(1, TestDb.Scalar(other, "SELECT count(*) FROM scan;"));
    }

    /// <summary>„Endgültig löschen“: Kein Name und kein Pfad des Laufs bleibt lesbar, auch nicht in freien Seiten oder der -wal-Datei.</summary>
    [Fact]
    public void Geloeschter_Lauf_steht_nicht_mehr_in_Datei_und_WAL()
    {
        using var db = new TestDb();
        var before = Marked("BleibtDavor");
        var gone = Marked("SollWeg");
        var after = Marked("BleibtDanach");
        using (var store = db.Open())
        {
            foreach (var scan in new[] { before, gone, after }) store.Save(scan);
            Assert.True(Occurrences(db, "SollWeg") > 0, "Der Suchtext steht vor dem Löschen nicht in der Datei – der Test prüft nichts");

            store.Delete(gone.Id);

            Assert.Equal(0, Occurrences(db, "SollWeg"));  // Fenster noch offen
            Assert.Null(store.Load(gone.Id));
            DeepAssert.Equal(before, store.Load(before.Id));
            DeepAssert.Equal(after, store.Load(after.Id));
            // Das Neuschreiben der Datei ändert keine Einstellung
            Assert.Equal("wal", JournalMode(store));
            Assert.Equal(2, TestDb.Scalar(store.Connection, "PRAGMA auto_vacuum;"));
            Assert.Equal(Schema.CurrentVersion, TestDb.Scalar(store.Connection, "PRAGMA user_version;"));
            Assert.Equal(Schema.ApplicationId, TestDb.Scalar(store.Connection, "PRAGMA application_id;"));
        }
        Assert.Equal(0, Occurrences(db, "SollWeg"));
        Assert.True(Occurrences(db, "BleibtDavor") > 0);
    }

    [Fact]
    public void Mehrere_geloeschte_und_aufgeraeumte_Laeufe_stehen_nicht_mehr_in_Datei_und_WAL()
    {
        using var db = new TestDb();
        ScanResult MarkedAt(string text, int day)
        {
            var scan = Marked(text);
            scan.StartedAt = scan.StartedAt.AddDays(day);
            scan.Request = scan.Request with { Targets = [@"\\FS01\Labor"] };  // Marked hat je Text ein eigenes Ziel
            return scan;
        }
        var runs = new[] { MarkedAt("WegEins", 1), MarkedAt("WegZwei", 2), MarkedAt("BleibtDavor", 3), MarkedAt("BleibtNeu", 4) };
        using var store = db.Open();
        var single = Marked("WegEinzeln");
        store.Save(single);
        foreach (var scan in runs) store.Save(scan);
        Assert.All(new[] { "WegEins", "WegZwei", "WegEinzeln" }, text => Assert.True(Occurrences(db, text) > 0, text));

        Assert.Equal((2, 2), store.Prune(runs[3], keep: 2));
        Assert.Equal((0, 0), (Occurrences(db, "WegEins"), Occurrences(db, "WegZwei")));
        store.Delete([single.Id]);
        Assert.Equal(0, Occurrences(db, "WegEinzeln"));
        DeepAssert.Equal(runs[2], store.Load(runs[2].Id));
        DeepAssert.Equal(runs[3], store.Load(runs[3].Id));
    }

    /// <summary>Bis 1.0.0 blieb der Inhalt gelöschter Läufe in der Datei stehen; das nächste Löschen räumt ihn mit weg.</summary>
    [Fact]
    public void Reste_frueherer_Loeschungen_verschwinden_beim_naechsten_Loeschen()
    {
        using var db = new TestDb();
        var stays = Marked("BleibtStehen");
        var old = Marked("AltRest");
        var next = Marked("NeuWeg");
        using (var store = db.Open())
            foreach (var scan in new[] { stays, old, next }) store.Save(scan);
        using (var raw = TestDb.Raw(db.File))
            TestDb.Execute(raw, $"PRAGMA foreign_keys = ON; DELETE FROM scan WHERE id = {old.Id}; PRAGMA incremental_vacuum;");
        Assert.True(Occurrences(db, "AltRest") > 0, "Ohne secure_delete gelöscht, trotzdem kein Rest – der Test prüft nichts");

        using (var store = db.Open())
        {
            store.Delete(next.Id);

            Assert.Equal(0, Occurrences(db, "AltRest"));
            Assert.Equal(0, Occurrences(db, "NeuWeg"));
            DeepAssert.Equal(stays, Assert.Single(store.List().Select(r => store.Load(r.Id))));
        }
    }

    [Fact]
    public void Loeschen_waehrend_ein_anderer_Prozess_liest_haengt_nicht_und_raeumt_beim_Schliessen_auf()
    {
        using var db = new TestDb();
        var gone = Marked("SollWeg");
        var store = db.Open();
        store.Save(Marked("BleibtDavor"));
        store.Save(gone);

        using (var other = TestDb.Raw(db.File))
        {
            // Offene Lesetransaktion: Die -wal-Datei lässt sich so lange nicht leeren
            TestDb.Execute(other, "BEGIN; SELECT count(*) FROM folder;");
            var sw = Stopwatch.StartNew();
            store.Delete(gone.Id);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(20), $"Löschen dauerte {sw.Elapsed}");
            Assert.Equal(2, TestDb.Scalar(other, "SELECT count(*) FROM scan;"));  // sein Stand bleibt bis zum Ende der Transaktion
            TestDb.Execute(other, "COMMIT;");
        }
        Assert.Single(store.List());
        store.Dispose();

        Assert.Equal(0, Occurrences(db, "SollWeg"));
    }

    /// <summary>Das Neuschreiben einer großen Datenbank hält das Fenster beim Schließen nicht auf – die Datei bleibt heil, der Lauf ist gelöscht.</summary>
    [Fact]
    public void Schliessen_waehrend_des_Loeschens_bricht_das_Neuschreiben_ab()
    {
        using var db = new TestDb();
        var stays = Marked("BleibtStehen");
        var old = Marked("AltRest");
        var next = Marked("NeuWeg");
        using (var first = db.Open())
            foreach (var scan in new[] { stays, old, next }) first.Save(scan);
        using (var raw = TestDb.Raw(db.File))
            TestDb.Execute(raw, $"PRAGMA foreign_keys = ON; DELETE FROM scan WHERE id = {old.Id};");

        var store = db.Open();
        var closing = new Thread(store.Dispose);
        // Sobald der Lauf gelöscht ist und bevor VACUUM anfängt, schließt der andere Thread und wartet auf die Sperre
        SQLitePCL.raw.sqlite3_commit_hook(store.Connection.Handle, _ =>
        {
            if (closing.ThreadState == System.Threading.ThreadState.Unstarted)
            {
                closing.Start();
                SpinWait.SpinUntil(() => closing.ThreadState.HasFlag(System.Threading.ThreadState.WaitSleepJoin), TimeSpan.FromSeconds(30));
            }
            return 0;
        }, null);
        store.Delete(next.Id);
        Assert.True(closing.Join(TimeSpan.FromSeconds(30)), "Schließen hängt");

        Assert.True(Occurrences(db, "AltRest") > 0, "Die Datei wurde trotzdem neu geschrieben");
        using var again = db.Open();
        Assert.Equal("ok", TestDb.Text(again.Connection, "PRAGMA integrity_check;"));
        DeepAssert.Equal(stays, Assert.Single(again.List().Select(r => again.Load(r.Id))));
    }

    /// <summary>Löschen hält die Schreibsperre so lange, wie das Neuschreiben dauert: Ein fertiger Scan wartet das ab.</summary>
    [Fact]
    public async Task Speichern_wartet_laenger_als_alles_andere_auf_die_Schreibsperre()
    {
        using var db = new TestDb();
        using var store = db.Open();
        store.Connection.DefaultTimeout = 1;
        using var other = TestDb.Raw(db.File);
        TestDb.Execute(other, "BEGIN IMMEDIATE;");

        var ex = Assert.Throws<ScanStoreException>(() => store.Delete(1));  // die übliche Wartezeit, hier 1 s
        Assert.True(ex.IsLocked);
        var save = Task.Run(() => store.Save(SampleScan.Create()));
        await Task.Delay(TimeSpan.FromSeconds(3));
        TestDb.Execute(other, "COMMIT;");

        Assert.True(await save > 0);
        Assert.Equal(1, store.Connection.DefaultTimeout);
    }

    /// <summary>Lässt sich die Datei nicht neu schreiben (kein Platz, belegt), ist trotzdem gelöscht, überschrieben und die Datei kleiner.</summary>
    [Fact]
    public void Ohne_VACUUM_wird_der_geloeschte_Lauf_trotzdem_ueberschrieben()
    {
        using var db = new TestDb();
        var gone = Marked("SollWeg");
        using (var store = db.Open())
        {
            store.Save(Marked("BleibtDavor"));
            store.Save(gone);
            var pages = TestDb.Scalar(store.Connection, "PRAGMA page_count;");
            using (var cmd = store.Connection.CreateCommand())
            {
                // Eine laufende Abfrage auf derselben Verbindung: VACUUM bricht damit ab
                cmd.CommandText = "SELECT id FROM scan UNION ALL SELECT id FROM scan;";
                using var reader = cmd.ExecuteReader();
                Assert.True(reader.Read());
                store.Delete(gone.Id);
            }
            Assert.Single(store.List());
            Assert.Equal(0, TestDb.Scalar(store.Connection, "PRAGMA freelist_count;"));
            Assert.True(TestDb.Scalar(store.Connection, "PRAGMA page_count;") < pages, "Datei schrumpft nicht");
        }
        Assert.Equal(0, Occurrences(db, "SollWeg"));
    }

    [Fact]
    public void Netzpfade_werden_erkannt()
    {
        Assert.True(DatabaseLocation.IsNetworkPath(@"\\server\freigabe\zutritt.db"));
        Assert.True(DatabaseLocation.IsNetworkPath(@"\\?\UNC\server\freigabe\zutritt.db"));
        Assert.True(DatabaseLocation.IsNetworkPath(@"\\localhost\c$\zutritt.db"));
        if (OperatingSystem.IsWindows())
        {
            var systemDrive = Path.GetPathRoot(Environment.SystemDirectory)!;
            Assert.False(DatabaseLocation.IsNetworkPath(Path.Combine(systemDrive, "Daten", "zutritt.db")));
            Assert.False(DatabaseLocation.IsNetworkPath(@"\\?\" + Path.Combine(systemDrive, "Daten", "zutritt.db")));
        }
    }

    /// <summary>Lauf über viele Datenbankseiten, der <paramref name="mark"/> in jedem Text trägt.</summary>
    private static ScanResult Marked(string mark)
    {
        var root = $@"\\FS01\{mark}";
        var scan = new ScanResult
        {
            StartedAt = new DateTimeOffset(2026, 10, 14, 20, 0, 0, TimeSpan.FromHours(2)),
            Machine = $"PC-{mark}",
            ScannedBy = $@"LAB\{mark}",
            Request = new ScanRequest { Targets = [root] },
        };
        scan.Shares.Add(new ShareInfo { Server = "FS01", Name = mark, LocalPath = $@"E:\{mark}", Remark = $"Freigabe {mark}" });
        for (var i = 0; i < 400; i++)
        {
            var sid = $"{SampleScan.Domain}-{5000 + i}";
            scan.Principals[sid] = new Principal { Sid = sid, Name = $@"LAB\{mark}{i:D3}", DisplayName = $"{mark} {i}", Kind = PrincipalKind.Benutzer };
            var folder = new FolderNode { Path = $@"{root}\Akte{i:D3}", Depth = 1, OwnerSid = sid, Error = $"Fehler {mark}" };
            folder.Aces.Add(new AceEntry { Sid = sid, Rights = SampleScan.Modify });
            scan.Folders.Add(folder);
            scan.Findings.Add(new Finding { RuleId = "ZT05", Severity = Severity.Mittel, Path = folder.Path, Sid = sid, Message = $"Befund {mark}" });
            scan.Errors.Add(new ScanError(folder.Path, $"Fehler {mark}"));
        }
        return scan;
    }

    /// <summary>Wie oft der Text in der Datenbankdatei und der -wal-Datei steht (SQLite speichert Texte als UTF-8).</summary>
    private static int Occurrences(TestDb db, string text)
    {
        var needle = Encoding.UTF8.GetBytes(text);
        var count = 0;
        foreach (var file in new[] { db.File, db.File + "-wal" })
        {
            if (!File.Exists(file)) continue;
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            var rest = bytes.AsSpan();
            for (int at; (at = rest.IndexOf(needle)) >= 0; rest = rest[(at + needle.Length)..]) count++;
        }
        return count;
    }

    private static string JournalMode(ScanStore store) => TestDb.Text(store.Connection, "PRAGMA journal_mode;");

    private static string Plan(ScanStore store, string sql)
    {
        using var cmd = store.Connection.CreateCommand();
        cmd.CommandText = "EXPLAIN QUERY PLAN " + sql;
        using var r = cmd.ExecuteReader();
        var lines = new List<string>();
        while (r.Read()) lines.Add(r.GetString(3));
        return string.Join(" | ", lines);
    }
}
