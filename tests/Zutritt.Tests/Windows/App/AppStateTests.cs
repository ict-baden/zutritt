// SPDX-License-Identifier: MIT
using Zutritt.Core;
using Zutritt.Core.Model;
using Zutritt.Tests.Storage;
using Zutritt.Tests.TestSupport;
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
