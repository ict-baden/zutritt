// SPDX-License-Identifier: MIT
using Zutritt.Cli;
using Zutritt.Core.Analysis;
using Zutritt.Core.Model;
using Zutritt.Core.Reports;
using Zutritt.Core.Storage;
using Zutritt.Tests.Reports;
using Zutritt.Tests.Storage;
using Zutritt.Tests.TestSupport;
using Zutritt.Tests.Windows.Scanning;

namespace Zutritt.Tests.Windows.App;

/// <summary>
/// Befehlszeile nach dem Scan: Scheitert das Speichern, gehen die Berichte trotzdem raus (Exitcode 3); was der Scan am
/// Ende braucht, wird vorher geprüft. In der Sammlung „Protokoll“: läuft allein, weil Konsole und Protokoll global sind.
/// </summary>
[Collection("Protokoll")]
public sealed class CommandLineScanTests : IDisposable
{
    private readonly TextWriter _out = Console.Out;
    private readonly TextWriter _err = Console.Error;
    private readonly StringWriter _stdout = new();
    private readonly StringWriter _stderr = new();

    public CommandLineScanTests()
    {
        Console.SetOut(_stdout);
        Console.SetError(_stderr);
    }

    public void Dispose()
    {
        Console.SetOut(_out);
        Console.SetError(_err);
    }

    [Fact]
    public void Speichern_scheitert_Berichte_werden_trotzdem_geschrieben()
    {
        using var db = new TestDb();
        using var store = db.Open();
        // Fehler erst beim Speichern, nicht bei der Vorab-Prüfung (die schreibt keine Zeilen)
        TestDb.Execute(store.Connection, "CREATE TRIGGER zt_test_fehler BEFORE INSERT ON scan BEGIN SELECT RAISE(ABORT, 'Testfehler'); END;");
        store.CheckWritable();
        var report = Path.Combine(db.Folder, "bericht.xlsx");

        int code = CommandLine.FinishScan(store, SampleScan.Create(), compare: true, [report]);

        Assert.Equal(CommandLine.ExitError, code);
        Assert.True(File.Exists(report));
        Assert.Contains("nicht gespeichert", _stderr.ToString());
        Assert.Contains("Exitcode 3", _stdout.ToString());
        Assert.Empty(store.List());
    }

    [Fact]
    public void Gespeicherter_Lauf_ergibt_den_Exitcode_der_Befunde()
    {
        using var db = new TestDb();
        using var store = db.Open();
        var scan = SampleScan.Create();

        int code = CommandLine.FinishScan(store, scan, compare: false, []);

        Assert.Equal(CommandLine.ExitCodeFor(scan), code);
        Assert.Single(store.List());
        Assert.Contains($"Lauf {scan.Id} gespeichert", _stdout.ToString());
    }

    [Fact]
    public void Zusammenfassung_nennt_Gruppen_ohne_lesbare_Mitglieder()
    {
        using var db = new TestDb();
        using var store = db.Open();
        var scan = SampleScan.Create();
        scan.Principals[SampleScan.QcTeam].MembersUnknown = true;
        CommandLine.FinishScan(store, scan, compare: false, []);
        Assert.Contains("Bei 1 Gruppe konnten die Mitglieder nicht gelesen werden", _stdout.ToString());

        // Ohne Gruppenauflösung bestellt: kein Hinweis
        _stdout.GetStringBuilder().Clear();
        scan.Request = scan.Request with { ResolveGroups = false };
        CommandLine.FinishScan(store, scan, compare: false, []);
        Assert.DoesNotContain("Gruppe", _stdout.ToString());
    }

    [PdfFact]
    public void Ordner_mit_eigenen_Rechten_sind_in_App_Befehlszeile_und_Berichten_dieselbe_Zahl()
    {
        // Bisher zeigte die Übersicht 42, Befehlszeile und Berichte 44 – die nannten auch nicht lesbare Ordner und Dateien
        using var db = new TestDb();
        using var store = db.Open();
        var scan = Demo.DemoData.Create().Newer;
        var file = new FolderNode { Path = scan.Folders[0].Path + @"\liste.xlsx", Depth = 1, IsFile = true };
        file.Aces.Add(new AceEntry { Sid = SampleScan.Everyone, Rights = SampleScan.Read });
        scan.Folders.Add(file);
        scan.Folders.Add(new FolderNode { Path = scan.Folders[0].Path + @"\gesperrt.xlsx", Depth = 1, IsFile = true, Error = "Zugriff verweigert" });
        // Erbt nur und steht allein wegen des Fehlers im Ergebnis
        var partly = new FolderNode { Path = scan.Folders[0].Path + @"\Voll", Depth = 1, Error = "Inhalt nicht auflistbar" };
        partly.Aces.Add(new AceEntry { Sid = SampleScan.Everyone, Rights = SampleScan.Read, IsInherited = true });
        scan.Folders.Add(partly);
        scan.Request = scan.Request with { IncludeFiles = true };
        scan.FilesVisited = 100;

        CommandLine.FinishScan(store, scan, compare: false, []);

        Assert.Equal(42, scan.FoldersWithOwnRights); // Kachel der Übersicht
        Assert.Contains(", davon 42 mit eigenen Rechten", _stdout.ToString());
        var data = ReportDataBuilder.Build(scan, null);
        Assert.Equal((42, 1), (data.Header.FoldersWithOwnRights, data.Header.FilesWithOwnRights));
        var pdf = PdfDom.Text(PdfReport.CreateDocument(data));
        Assert.Contains("42 der Ordner haben eigene Rechte oder sind Wurzeln", pdf);
        Assert.Contains("Dazu sind 2 Ordner aufgeführt, deren Rechte nicht lesbar waren.", pdf);
        Assert.Contains("1 weiterer Ordner erbt nur und ist wegen eines Lesefehlers aufgeführt.", pdf);
    }

    [Fact]
    public void Vergleich_mit_nicht_erreichbarem_Ziel_meldet_nichts_als_behoben()
    {
        using var db = new TestDb();
        using var store = db.Open();
        var older = SampleScan.Create(DateTimeOffset.Now.AddDays(-1));
        older.Findings.AddRange(FindingRules.Evaluate(older));
        store.Save(older);
        // Wie ihn der Scanner liefert, wenn der Server aus ist
        const string unreachable = "Ziel nicht erreichbar: Netzwerkpfad nicht gefunden";
        var newer = new ScanResult { StartedAt = DateTimeOffset.Now, FinishedAt = DateTimeOffset.Now, Request = older.Request };
        newer.Folders.Add(new FolderNode { Path = @"\\FS01\Labor", Error = unreachable });
        newer.Errors.Add(new ScanError(@"\\FS01\Labor", unreachable));
        newer.Findings.AddRange(FindingRules.Evaluate(newer));

        CommandLine.FinishScan(store, newer, compare: true, []);

        Assert.Contains("1 neue, 0 behobene Befunde", _stdout.ToString());
        Assert.Contains($"Achtung: Nicht vergleichbar: {older.Findings.Count} Befunde und 5 Ordner", _stdout.ToString());
    }

    [Fact]
    public void Vergleich_nennt_neue_Eintraege_und_Freigabe_Rechte()
    {
        // Bisher standen hier lauter Nullen: Der Ordner erbte vorher nur, und die Gruppe hat keine lesbaren Mitglieder
        using var db = new TestDb();
        using var store = db.Open();
        const string fremd = "S-1-5-21-9-9-9-1500";
        static ScanResult Run(DateTimeOffset started, bool changed)
        {
            var scan = SampleScan.Create(started);
            scan.Principals[fremd] = new Principal { Sid = fremd, Name = @"X\Fremd", Kind = PrincipalKind.Gruppe, MembersUnknown = true };
            if (changed)
            {
                var folder = new FolderNode { Path = @"\\FS01\Labor\Neu", Depth = 1, ShareUnc = @"\\FS01\Labor", OwnerSid = SampleScan.Administrators };
                folder.Aces.Add(new AceEntry { Sid = fremd, Rights = SampleScan.Modify });
                folder.Aces.AddRange(scan.Folders[0].Aces.Select(a => a with { IsInherited = true }));
                scan.Folders.Add(folder);
                scan.Shares[0] = scan.Shares[0] with { Permissions = [.. scan.Shares[0].Permissions, new ShareAce(fremd, ShareAccess.Aendern, false)] };
            }
            scan.Findings.AddRange(FindingRules.Evaluate(scan));
            return scan;
        }
        store.Save(Run(DateTimeOffset.Now.AddDays(-1), changed: false));

        CommandLine.FinishScan(store, Run(DateTimeOffset.Now, changed: true), compare: true, []);

        Assert.Contains("0 neue, 0 behobene Befunde, 0 Zugriffsänderungen, 1 ACL-Änderungen, 0 Mitgliedschaftsänderungen, "
            + "1 Ordner mit neuen oder entfallenen eigenen Rechten, 1 Änderungen an Freigabe-Rechten.", _stdout.ToString());
    }

    [Fact]
    public void Gescheiterter_Vergleich_nennt_seinen_Fehlercode_der_Bericht_entsteht()
    {
        using var db = new TestDb();
        using var store = db.Open();
        var older = SampleScan.Create(DateTimeOffset.Now.AddDays(-1));
        store.Save(older);
        AppStateTests.Break(db, older.Id);
        var scan = SampleScan.Create(DateTimeOffset.Now);
        var report = Path.Combine(db.Folder, "bericht.xlsx");

        int code = CommandLine.FinishScan(store, scan, compare: true, [report]);

        Assert.Equal(CommandLine.ExitCodeFor(scan), code);
        Assert.StartsWith("Vergleich nicht möglich: ", _stderr.ToString());
        Assert.Contains("(Fehler ZUT-0402)", _stderr.ToString());
        Assert.True(File.Exists(report));
        Assert.Equal(2, store.List().Count);
    }

    /// <summary>Befehl wie getippt, ohne Konsole und ohne das echte Protokoll.</summary>
    private int Execute(params string[] args)
    {
        _stdout.GetStringBuilder().Clear();
        _stderr.GetStringBuilder().Clear();
        return CommandLine.Execute(args, _ => { });
    }

    [Theory]
    [InlineData("--behalten")]
    [InlineData("--keep")]
    public void Scan_mit_Behalten_loescht_aeltere_Laeufe_derselben_Ziele(string option)
    {
        using var db = new TestDb();
        using var folder = new TempFolder();
        using var elsewhere = new TempFolder();
        string[] scan = ["scan", folder.Path, "--db", db.File];
        for (int i = 0; i < 3; i++) Assert.NotEqual(CommandLine.ExitError, Execute(scan));
        Assert.DoesNotContain("gelöscht", _stdout.ToString()); // ohne die Option bleibt alles stehen
        Execute("scan", elsewhere.Path, "--db", db.File);

        int code = Execute([.. scan, option, "2", "--vergleich"]);

        Assert.NotEqual(CommandLine.ExitError, code);
        Assert.Contains("2 ältere Läufe mit denselben Zielen gelöscht, 2 behalten.", _stdout.ToString());
        Assert.Contains("Seit dem Lauf vom ", _stdout.ToString());
        using var store = db.Open();
        Assert.Equal([5, 4, 3], store.List().Select(r => r.Id));
    }

    [Theory]
    [InlineData("--behalten", "0")]
    [InlineData("--keep", "0")]
    [InlineData("--keep", "-1")]
    [InlineData("--behalten", "alle")]
    [InlineData("--keep", "2,5")]
    public void Ungueltige_Zahl_zu_Behalten_bricht_vor_allem_anderen_ab(string option, string value)
    {
        using var db = new TestDb();
        Assert.Equal(CommandLine.ExitError, Execute("scan", db.Folder, "--db", db.File, option, value));
        Assert.StartsWith($"Fehler ZUT-0101: „{option}“ erwartet eine ganze Zahl ab 1, nicht „{value}“.", _stderr.ToString());
        Assert.False(File.Exists(db.File));
    }

    [Fact]
    public void Nach_einem_Lauf_mit_Exitcode_3_loescht_Behalten_nichts()
    {
        using var db = new TestDb();
        using var store = db.Open();
        for (int i = 3; i > 0; i--) store.Save(SampleScan.Create(DateTimeOffset.Now.AddDays(-i)));
        var before = store.List().Select(r => r.Id).ToList();

        // Kein Ziel erreichbar
        var off = new ScanResult { StartedAt = DateTimeOffset.Now, FinishedAt = DateTimeOffset.Now, Request = SampleScan.Create().Request };
        off.Folders.Add(new FolderNode { Path = @"\\FS01\Labor", Error = "Ziel nicht erreichbar: Netzwerkpfad nicht gefunden" });
        Assert.Equal(CommandLine.ExitError, CommandLine.FinishScan(store, off, compare: false, [], keep: 1));
        Assert.Contains("Ältere Läufe wurden nicht gelöscht, weil dieser Lauf mit Exitcode 3 endet.", _stdout.ToString());
        Assert.Equal([off.Id, .. before], store.List().Select(r => r.Id));

        // Bericht nicht geschrieben: Mit dem Vorgänger lässt er sich nachholen
        var scan = SampleScan.Create(DateTimeOffset.Now);
        Assert.Equal(CommandLine.ExitError, CommandLine.FinishScan(store, scan, compare: true, [Path.Combine(db.File, "bericht.xlsx")], keep: 1));
        Assert.Equal([scan.Id, off.Id, .. before], store.List().Select(r => r.Id));

        // Nicht gespeichert
        TestDb.Execute(store.Connection, "CREATE TRIGGER zt_test_fehler BEFORE INSERT ON scan BEGIN SELECT RAISE(ABORT, 'Testfehler'); END;");
        Assert.Equal(CommandLine.ExitError, CommandLine.FinishScan(store, SampleScan.Create(DateTimeOffset.Now), compare: false, [], keep: 1));
        Assert.Equal([scan.Id, off.Id, .. before], store.List().Select(r => r.Id));
    }

    [Fact]
    public void Scheitert_das_Aufraeumen_bleibt_der_Exitcode_des_Scans()
    {
        using var db = new TestDb();
        using var store = db.Open();
        store.Save(SampleScan.Create(DateTimeOffset.Now.AddDays(-1)));
        TestDb.Execute(store.Connection, "CREATE TRIGGER zt_test_fehler BEFORE DELETE ON scan BEGIN SELECT RAISE(ABORT, 'Testfehler'); END;");
        var scan = SampleScan.Create(DateTimeOffset.Now);

        int code = CommandLine.FinishScan(store, scan, compare: false, [], keep: 1);

        Assert.Equal(CommandLine.ExitCodeFor(scan), code);
        Assert.StartsWith("Fehler ZUT-0205: Die älteren Läufe konnten nicht gelöscht werden.", _stderr.ToString());
        Assert.Equal(2, store.List().Count);
    }

    [Theory]
    [InlineData("loeschen")]
    [InlineData("delete")]
    public void Loeschen_entfernt_die_genannten_Laeufe(string command)
    {
        using var db = new TestDb();
        var started = new DateTimeOffset(new DateTime(2026, 10, 5, 6, 0, 0, DateTimeKind.Local));
        using (var store = db.Open())
            for (int i = 0; i < 3; i++) store.Save(SampleScan.Create(started.AddDays(i)));

        Assert.Equal(CommandLine.ExitClean, Execute(command, "3", "1", "3", "--db", db.File));

        Assert.Equal(["Lauf 3 vom 07.10.2026, 06:00 gelöscht.", "Lauf 1 vom 05.10.2026, 06:00 gelöscht."],
            _stdout.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        using var after = db.Open();
        Assert.Equal(2, Assert.Single(after.List()).Id);
    }

    [Fact]
    public void Loeschen_mit_einer_unbekannten_Nummer_loescht_nichts()
    {
        using var db = new TestDb();
        using (var store = db.Open()) store.Save(SampleScan.Create());

        Assert.Equal(CommandLine.ExitError, Execute("loeschen", "1", "99", "7", "--db", db.File));

        Assert.Contains("Fehler ZUT-0204: Es wurde nichts gelöscht. Unbekannte Id: 99, 7.", _stderr.ToString());
        Assert.Equal("", _stdout.ToString());
        using var after = db.Open();
        Assert.Single(after.List());
    }

    [Theory]
    [InlineData]
    [InlineData("eins")]
    [InlineData("1", "-2")]
    [InlineData("1-3")]
    public void Loeschen_ohne_brauchbare_Nummer_erklaert_den_Aufruf(params string[] ids)
    {
        using var db = new TestDb();
        using (var store = db.Open()) store.Save(SampleScan.Create());
        Assert.Equal(CommandLine.ExitError, Execute(["loeschen", .. ids, "--db", db.File]));
        Assert.StartsWith("Fehler ZUT-0101: Aufruf: Zutritt.exe loeschen <id> [<id> …]", _stderr.ToString());
        using var after = db.Open();
        Assert.Single(after.List());
    }

    [Fact]
    public void Fehlende_Datenbank_wird_nicht_angelegt_und_eine_gesperrte_nicht_fehlend_genannt()
    {
        using var db = new TestDb();
        var report = Path.Combine(db.Folder, "bericht.xlsx");
        string[][] commands = [["loeschen", "1"], ["bericht", "1", "--bericht", report], ["liste"]];
        foreach (var command in commands[..2])
        {
            Assert.Equal(CommandLine.ExitError, Execute([.. command, "--db", db.File]));
            Assert.Contains($"Fehler ZUT-0201: Die Datenbank {db.File} gibt es nicht.", _stderr.ToString());
        }
        Assert.Equal(CommandLine.ExitClean, Execute("liste", "--db", db.File));
        Assert.StartsWith("Noch keine Datenbank vorhanden", _stdout.ToString());
        Assert.Empty(Directory.GetFileSystemEntries(db.Folder));

        // Vorhanden, aber im gesperrten Profil eines Dienstkontos: „liste“ meldete auch dann „Noch keine Datenbank vorhanden“
        using (var store = db.Open()) store.Save(SampleScan.Create());
        TempFolder.BreakInheritance(db.Folder, keepInherited: false);
        foreach (var command in commands)
        {
            Assert.Equal(CommandLine.ExitError, PrivilegeScope.WithoutBackupPrivilege(() => Execute([.. command, "--db", db.File])));
            Assert.Contains($"Fehler ZUT-0201: Die Datenbank „{db.File}“ kann nicht geöffnet werden. Zugriff auf die Datenbank verweigert.", _stderr.ToString());
        }
    }

    [Theory]
    [InlineData("de-DE", "loeschen", "--behalten N", "delete", "--keep")]
    [InlineData("en-US", "delete", "--keep N", "loeschen", "--behalten")]
    [InlineData("es-ES", "delete", "--keep N", "loeschen", "--behalten")]
    [InlineData("fr-FR", "delete", "--keep N", "loeschen", "--behalten")]
    [InlineData("zh-Hans", "delete", "--keep N", "loeschen", "--behalten")]
    public void Hilfe_nennt_Loeschen_und_Behalten(string culture, string command, string option, string otherCommand, string otherOption)
    {
        using var _ = TestCulture.Use(culture);
        Assert.Equal(CommandLine.ExitClean, Execute("--help"));
        var help = _stdout.ToString();
        Assert.Contains($"  Zutritt.exe {command} <id> [<id> …] [--db <", help);
        Assert.Contains("\n  Zutritt.exe --db <", help);
        Assert.Contains($"  {option} ", help);
        Assert.Contains(otherCommand, help);
        Assert.Contains(otherOption, help);
    }

    [Fact]
    public void Datenbank_unter_einer_Datei_bricht_vor_dem_Scan_ab()
    {
        using var temp = new TempFolder();
        var file = Path.Combine(temp.Path, "datei.txt");
        File.WriteAllText(file, "x");

        var ex = Assert.Throws<CommandLine.PreconditionException>(() => CommandLine.OpenStoreForScan(Path.Combine(file, "zutritt.db")));
        Assert.Contains("Es wurde nicht gescannt", ex.Message);
    }

    [Fact]
    public void Schreibgeschuetzte_Datenbank_bricht_vor_dem_Scan_ab()
    {
        using var db = new TestDb();
        using (var first = db.Open()) first.Save(SampleScan.Create());
        File.SetAttributes(db.File, File.GetAttributes(db.File) | FileAttributes.ReadOnly);
        try
        {
            var ex = Assert.Throws<CommandLine.PreconditionException>(() => CommandLine.OpenStoreForScan(db.File));
            Assert.Contains("Es wurde nicht gescannt", ex.Message);
        }
        finally
        {
            File.SetAttributes(db.File, File.GetAttributes(db.File) & ~FileAttributes.ReadOnly);
        }
    }
}
