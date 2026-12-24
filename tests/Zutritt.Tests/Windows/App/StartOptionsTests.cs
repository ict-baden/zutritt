// SPDX-License-Identifier: MIT
using Zutritt.Cli;
using Zutritt.Tests.Storage;
using Zutritt.Tests.TestSupport;
using Zutritt.UI.Pages;

namespace Zutritt.Tests.Windows.App;

/// <summary>Was ein Aufruf startet: Fenster (auch mit einer anderen Datenbank), Demo oder Befehlszeile.</summary>
[Collection("Protokoll")]
public sealed class StartOptionsTests
{
    [Fact]
    public void Ohne_Angaben_startet_das_Fenster_mit_der_eigenen_Datenbank() =>
        Assert.Equal(new StartOptions(AppMode.Normal), StartOptions.Parse([]));

    [Theory]
    [InlineData("--db")]
    [InlineData("--DB")]
    public void Db_allein_oeffnet_das_Fenster_mit_dieser_Datei(string option)
    {
        Assert.Equal(new StartOptions(AppMode.Normal, DatabasePath: @"D:\Läufe\x.db"), StartOptions.Parse([option, @" D:\Läufe\alt\..\x.db "]));
        Assert.Equal(Path.GetFullPath("x.db"), StartOptions.Parse([option, "x.db"]).DatabasePath);
        Assert.Equal(Path.Combine(Path.GetFullPath(Environment.GetEnvironmentVariable("TEMP")!), "x.db"), StartOptions.Parse([option, @"%TEMP%\x.db"]).DatabasePath);
    }

    [Theory]
    [InlineData("--db")]
    [InlineData("--db", "")]
    [InlineData("--db", " ")]
    [InlineData("--db", "--demo")]
    [InlineData("--db", "x.db", "scan")]
    [InlineData("--db", "x.db", "liste")]
    public void Db_ohne_Wert_oder_vor_einem_Befehl_erklaert_den_Aufruf(params string[] args)
    {
        Assert.Equal(new StartOptions(AppMode.CommandLine), StartOptions.Parse(args));

        var error = new StringWriter();
        var previous = Console.Error;
        Console.SetError(error);
        try
        {
            Assert.Equal(CommandLine.ExitError, CommandLine.Execute(args, _ => Assert.Fail("Kein Befehl, kein Protokoll")));
        }
        finally
        {
            Console.SetError(previous);
        }
        Assert.StartsWith("Fehler ZUT-0101: „--db“ ohne Befehl öffnet das Fenster mit einer anderen Datenbank: Zutritt.exe --db <pfad>.", error.ToString());
    }

    [Theory]
    [InlineData("scan", @"D:\Daten", "--db", "x.db")]
    [InlineData("liste", "--db", "x.db")]
    public void Hinter_einem_Befehl_bleibt_db_dessen_Option(params string[] args) =>
        Assert.Equal(new StartOptions(AppMode.CommandLine), StartOptions.Parse(args));

    [Theory]
    [InlineData(@"D:\Mit Leerzeichen\zutritt.db")]
    [InlineData(@"\\FS01\Läufe$\zutritt.db")]
    public void Zweites_Fenster_bekommt_genau_die_gewaehlte_Datei(string database)
    {
        var start = InfoPage.WindowFor(@"C:\Programme\Zutritt.exe", database);
        Assert.Equal(new StartOptions(AppMode.Normal, DatabasePath: database), StartOptions.Parse([.. start.ArgumentList]));
        Assert.False(start.UseShellExecute);
    }

    [Fact]
    public async Task Fenster_zeigt_die_Datenbank_aus_dem_Aufruf()
    {
        using var db = new TestDb();
        using (var store = db.Open()) store.Save(SampleScan.Create());

        using var state = AppState.For(StartOptions.Parse(["--db", db.File]));
        Assert.Equal((db.File, true, false), (state.DatabasePath, state.IsOtherDatabase, state.IsDemo));
        Assert.Single(await state.ListRunsAsync());

        using var demo = AppState.For(StartOptions.Parse(["--demo"]));
        Assert.Equal((false, true), (demo.IsOtherDatabase, demo.IsDemo));
    }
}
