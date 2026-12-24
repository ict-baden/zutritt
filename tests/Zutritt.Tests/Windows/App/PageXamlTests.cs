// SPDX-License-Identifier: MIT
using System.Windows.Controls;
using System.Xml.Linq;
using Zutritt.UI;
using Zutritt.UI.Pages;

namespace Zutritt.Tests.Windows.App;

/// <summary>
/// Strg+C in den Tabellen: Spalten mit eigener Vorlage kopieren nur, was ausdrücklich angegeben ist – ohne Angabe fehlte
/// ausgerechnet der Pfad in der Zwischenablage. Geprüft am Text der Seiten und an den Zeilentypen dahinter.
/// </summary>
public sealed class PageXamlTests
{
    private static readonly XNamespace Ui = "clr-namespace:Zutritt.UI";

    /// <summary>Alle Spalten mit Überschrift, die eine eigene Vorlage haben: Seite, Tabelle, Überschrift, was kopiert wird.</summary>
    private static List<(string Page, string Table, string Header, string? Copy)> Columns()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Pages");
        var list = new List<(string, string, string, string?)>();
        foreach (var file in Directory.EnumerateFiles(folder, "*.xaml"))
        {
            var page = Path.GetFileNameWithoutExtension(file);
            foreach (var column in XDocument.Load(file).Descendants().Where(e => e.Name.LocalName is "DataGridTemplateColumn" or "GridViewColumn"))
            {
                if ((string?)column.Attribute("Header") is not { } header) continue;
                var table = column.Ancestors().First(e => e.Name.LocalName is "DataGrid" or "ListView");
                list.Add((page, (string)table.Attributes().First(a => a.Name.LocalName == "Name"), header, column.Name.LocalName == "GridViewColumn"
                    ? (string?)column.Attribute(Ui + "ListTable.Copy")
                    : ((string?)column.Attribute("ClipboardContentBinding"))?.Replace("{Binding ", "").TrimEnd('}')));
            }
        }
        return list;
    }

    [Fact]
    public void Jede_Vorlagenspalte_mit_Ueberschrift_sagt_was_Strg_C_kopiert()
    {
        var columns = Columns();
        Assert.True(columns.Count >= 19, $"nur {columns.Count} Spalten gefunden");
        Assert.DoesNotContain(columns, c => string.IsNullOrEmpty(c.Copy));
    }

    [Fact]
    public void Kopiert_wird_Text_den_es_in_der_Zeile_gibt()
    {
        var rows = new Dictionary<(string, string), Type>
        {
            [("ComparisonPage", "FindingsGrid")] = typeof(ComparisonPage.FindingRow),
            [("ComparisonPage", "AccessGrid")] = typeof(ComparisonPage.AccessRow),
            [("ComparisonPage", "AcesGrid")] = typeof(ComparisonPage.AceRow),
            [("FoldersPage", "AcesGrid")] = typeof(FoldersPage.AceRow),
            [("FoldersPage", "PeopleTable")] = typeof(FoldersPage.PersonRow),
            [("FoldersPage", "FindingsGrid")] = typeof(FoldersPage.FindingRow),
            [("PeoplePage", "AccessTable")] = typeof(PeoplePage.AccessRow),
            [("FindingsPage", "FindingsList")] = typeof(FindingsPage.FindingRow),
            [("OverviewPage", "RunsGrid")] = typeof(OverviewPage.RunRow),
        };
        // Ein Schreibfehler im Namen kopierte ohne Fehlermeldung nichts, eine Aufzählung ihren deutschen Namen in jeder Sprache
        foreach (var (page, table, header, copy) in Columns())
            Assert.True(rows[(page, table)].GetProperty(copy!)?.PropertyType == typeof(string), $"{page}/{table}, {header}: {copy}");
    }

    [Fact]
    public void Schlanke_Tabelle_kopiert_die_gewaehlte_Zeile_mit_Tabulatoren()
    {
        string? text = null;
        var thread = new Thread(() =>
        {
            var view = new GridView();
            foreach (var property in new[] { "Path", "Right", "ViaFull", null })
            {
                var column = new GridViewColumn();
                ListTable.SetCopy(column, property);
                view.Columns.Add(column);
            }
            var list = new ListView { View = view };
            list.Items.Add(new PeoplePage.AccessRow(@"D:\Daten\A", "Lesen", default, "", "Team", @"T\Team", ""));
            list.Items.Add(new PeoplePage.AccessRow(@"D:\Daten\B", "Ändern", default, "", "Team", @"T\Team", ""));
            list.SelectedIndex = 1;
            text = ListTable.CopyText(list);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Equal("D:\\Daten\\B\tÄndern\tT\\Team", text);
    }
}
