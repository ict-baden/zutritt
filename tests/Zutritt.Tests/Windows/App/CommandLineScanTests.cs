// SPDX-License-Identifier: MIT
using Zutritt.Cli;
using Zutritt.Core.Analysis;
using Zutritt.Core.Model;
using Zutritt.Core.Reports;
using Zutritt.Core.Storage;
using Zutritt.Tests.Reports;
using Zutritt.Tests.Storage;
using Zutritt.Tests.TestSupport;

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
