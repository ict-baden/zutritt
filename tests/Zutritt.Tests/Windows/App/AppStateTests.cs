// SPDX-License-Identifier: MIT
using Zutritt.Core;
using Zutritt.Core.Model;
using Zutritt.Core.Storage;
using Zutritt.Tests.Storage;
using Zutritt.Tests.TestSupport;
using Zutritt.Tests.Windows.Scanning;
using Zutritt.UI;
using Zutritt.UI.Pages;

namespace Zutritt.Tests.Windows.App;

/// <summary>
/// Nach dem Scan in der Oberfläche (Befund der Prüfung: Ein fertiger Scan ging verloren, wenn das Speichern scheiterte;
/// ohne geöffnete Datenbank meldete die Übersicht „Scan abgeschlossen“ ohne jeden Hinweis).
/// </summary>
public sealed class AppStateTests
{
    [Fact]
    public async Task Ohne_Datenbank_wird_der_Lauf_geladen_und_als_nicht_gespeichert_gemeldet()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "zutritt.db");
        File.WriteAllText(path, "keine SQLite-Datenbank, sondern eine fremde Datei mit genug Text für einen Dateikopf");
        using var state = AppState.Open(path);
        Assert.Null(state.Store);
        Assert.NotNull(state.StartupProblem);

        var scan = SampleScan.Create();
        var notSaved = (await state.AdoptAsync(scan)).NotSaved;

        Assert.Same(scan, state.Scan);
        Assert.NotNull(notSaved);
        Assert.Contains(ErrorCodes.DatabaseOpen, notSaved);
        Assert.Contains("keine Datenbank", notSaved);
    }

    [Fact]
    public async Task Scheitert_das_Speichern_bleibt_der_Lauf_geladen()
    {
        using var db = new TestDb();
        using var state = AppState.Open(db.File);
        Assert.NotNull(state.Store);
        // Die Datei kaputt machen, während Zutritt sie offen hat: Speichern und Vergleich scheitern
        using (var raw = TestDb.Raw(db.File)) TestDb.Execute(raw, "DROP TABLE finding; DROP TABLE scan;");

        var scan = SampleScan.Create();
        var notSaved = (await state.AdoptAsync(scan)).NotSaved;

        Assert.Same(scan, state.Scan);
        Assert.Null(state.Comparison);
        Assert.NotNull(notSaved);
        Assert.Contains(ErrorCodes.DatabaseSave, notSaved);
    }

    [Fact]
    public async Task Gespeicherter_Lauf_meldet_nichts()
    {
        using var db = new TestDb();
        using var state = AppState.Open(db.File);
        var scan = SampleScan.Create();

        Assert.Equal(new AdoptProblems(null, null), await state.AdoptAsync(scan));
        Assert.Same(scan, state.Scan);
        Assert.True(scan.Id > 0);
    }

    [Fact]
    public async Task Gescheiterter_Vergleich_wird_gemeldet_der_Lauf_ist_gespeichert_und_geladen()
    {
        using var db = new TestDb();
        using var state = AppState.Open(db.File);
        var older = SampleScan.Create(DateTimeOffset.Now.AddDays(-1));
        await state.AdoptAsync(older);
        Break(db, older.Id);

        var scan = SampleScan.Create(DateTimeOffset.Now);
        var problems = await state.AdoptAsync(scan);

        Assert.Null(problems.NotSaved);
        Assert.Contains(ErrorCodes.ComparisonFailed, problems.NotCompared);
        Assert.Same(scan, state.Scan);
        Assert.Null(state.Comparison);
        var (kind, text) = OverviewPage.DoneNotice(scan, problems);
        Assert.Equal(NoticeKind.Warning, kind);
        Assert.StartsWith("Scan abgeschlossen: ", text);
        Assert.Contains("Vergleich nicht möglich: ", text);

        // Auch später öffnen: Ein beschädigter Vorgänger sperrt den Lauf nicht
        state.SetScan(null, null);
        Assert.Contains(ErrorCodes.ComparisonFailed, await state.OpenRunAsync(scan.Id));
        Assert.Equal(scan.Id, state.Scan?.Id);
    }

    [Fact]
    public async Task Andere_Datenbank_zeigt_ihre_Laeufe_mit_Dateinamen_im_Titel()
    {
        using var db = new TestDb();
        var other = Path.Combine(db.Folder, "Dienstkonto.db");
        using (var store = new ScanStore(other)) store.Save(SampleScan.Create());

        using var state = AppState.OpenOther(other);

        Assert.Null(state.StartupProblem);
        Assert.Equal(1, Assert.Single(await state.ListRunsAsync()).Id);
        Assert.Null(await state.OpenRunAsync(1));
        Assert.Equal("Zutritt – Freigaben-Rechte – Dienstkonto.db", MainWindow.TitleFor(state));
        using var own = AppState.Open(db.File);
        Assert.Equal("Zutritt – Freigaben-Rechte", MainWindow.TitleFor(own));
    }

    [Fact]
    public async Task Fehlende_andere_Datenbank_wird_gemeldet_und_nicht_angelegt()
    {
        using var temp = new TempFolder();
        var own = File.GetLastWriteTimeUtc(ScanStore.DefaultPath);
        foreach (var path in new[] { Path.Combine(temp.Path, "fehlt.db"), Path.Combine(temp.Path, "neu", "fehlt.db"), temp.Path })
        {
            using var state = AppState.OpenOther(path);

            Assert.Null(state.Store);
            Assert.Equal(path, state.DatabasePath);
            Assert.Equal($"Die Datenbank „{path}“ lässt sich nicht öffnen (Datei nicht gefunden. (Fehler ZUT-0201)). "
                + "Läufe werden in dieser Sitzung nicht gespeichert.", state.StartupProblem);
            Assert.Empty(await state.ListRunsAsync());
            Assert.EndsWith(" – " + Path.GetFileName(path), MainWindow.TitleFor(state));
        }
        Assert.Empty(Directory.GetFileSystemEntries(temp.Path));
        Assert.Equal(own, File.GetLastWriteTimeUtc(ScanStore.DefaultPath));
    }

    [Fact]
    public void Gesperrter_Ordner_einer_anderen_Datenbank_heisst_nicht_nicht_gefunden()
    {
        // Der Normalfall bei einem Dienstkonto: Sein Profil ist ohne Administratorrechte zu
        using var temp = new TempFolder();
        var folder = temp.Sub("Profil");
        var path = Path.Combine(folder, "zutritt.db");
        using (var store = new ScanStore(path)) store.Save(SampleScan.Create());
        TempFolder.BreakInheritance(folder, keepInherited: false);

        using var state = PrivilegeScope.WithoutBackupPrivilege(() => AppState.OpenOther(path));

        Assert.Null(state.Store);
        Assert.Contains("kann nicht geöffnet werden. Zugriff auf die Datenbank verweigert. (Fehler ZUT-0201))", state.StartupProblem);
    }

    [Fact]
    public async Task Zwei_Fenster_auf_derselben_Datenbank_stoeren_sich_nicht()
    {
        using var db = new TestDb();
        using var first = AppState.Open(db.File);
        using var second = AppState.OpenOther(db.File);

        // Beide speichern gleichzeitig, danach sehen beide alles
        var started = DateTimeOffset.Now;
        await Task.WhenAll(Enumerable.Range(0, 10).Select(i => (i % 2 == 0 ? first : second).AdoptAsync(SampleScan.Create(started.AddMinutes(i)))));
        Assert.Equal(10, (await first.ListRunsAsync()).Count);
        Assert.Equal((await first.ListRunsAsync()).Select(r => r.Id), (await second.ListRunsAsync()).Select(r => r.Id));

        // In einem gelöscht: Das andere sagt es, statt einen halben Lauf zu zeigen
        await first.OpenRunAsync(3);
        await second.DeleteRunAsync(3);
        Assert.Equal(3, first.Scan?.Id);
        var ex = await Assert.ThrowsAsync<ScanStoreException>(() => first.OpenRunAsync(3));
        Assert.Equal((ErrorCodes.DatabaseRead, "Lauf 3 gibt es nicht mehr."), (ex.ErrorCode, ex.Message));
        Assert.Equal(9, (await first.ListRunsAsync()).Count);
    }

    /// <summary>Ein Wert, den kein Zutritt schreibt – der Lauf lässt sich danach nicht mehr laden.</summary>
    internal static void Break(TestDb db, long id)
    {
        using var raw = TestDb.Raw(db.File);
        TestDb.Execute(raw, $"UPDATE scan SET finished_at = 'kein Datum' WHERE id = {id};");
    }

    [Fact]
    public void Meldung_nach_dem_Scan_ist_nur_ohne_Probleme_ein_Erfolg()
    {
        var none = new AdoptProblems(null, null);
        var scan = SampleScan.Create();
        Assert.Equal((NoticeKind.Success, "Scan abgeschlossen: 1.234 Ordner geprüft, 0 Befunde."), OverviewPage.DoneNotice(scan, none));

        var off = new ScanResult { Request = scan.Request };
        off.Folders.Add(new FolderNode { Path = @"\\FS01\Labor", Error = "Ziel nicht erreichbar: Netzwerkpfad nicht gefunden" });
        var (kind, text) = OverviewPage.DoneNotice(off, none);
        Assert.Equal(NoticeKind.Warning, kind);
        Assert.Contains("0 Ordner geprüft", text);
        Assert.Contains("1 von 1 Zielen bzw. Freigaben konnten nicht geprüft werden", text);

        (kind, text) = OverviewPage.DoneNotice(scan, new AdoptProblems("Platte voll. (Fehler ZUT-0203)", null));
        Assert.Equal(NoticeKind.Warning, kind);
        Assert.StartsWith("Scan abgeschlossen, aber nicht gespeichert: Platte voll. (Fehler ZUT-0203)", text);
    }
}
