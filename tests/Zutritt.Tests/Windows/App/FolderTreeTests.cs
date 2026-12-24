// SPDX-License-Identifier: MIT
using Zutritt.Core.Analysis;
using Zutritt.Tests.TestSupport;
using Zutritt.UI;

namespace Zutritt.Tests.Windows.App;

/// <summary>Ordnerbaum der Seite „Ordner“ – ohne Fenster.</summary>
public sealed class FolderTreeTests
{
    [Theory]
    [InlineData("de-DE")]
    [InlineData("en-US")]
    [InlineData("zh-Hans")]
    public void Farbe_des_Befunds_haengt_nicht_an_der_Sprache(string culture)
    {
        // Die Punkte im Baum vergleichen mit „Hoch“, „Mittel“ …; mit der übersetzten Beschriftung blieben sie auf Englisch weg
        using var _ = TestCulture.Use(culture);
        var scan = SampleScan.Create();
        scan.Findings.AddRange(FindingRules.Evaluate(scan));
        var tree = FolderTree.Build(scan);

        Assert.Equal("Hoch", tree.Find(@"\\FS01\Labor\QC")!.FindingTone);
        Assert.Equal("Mittel", tree.Find(@"\\FS01\Labor\Archiv")!.FindingTone);
        Assert.Equal("Info", tree.Find(@"\\FS01\Labor\Personal")!.FindingTone);
        Assert.Equal("", tree.Find(@"\\FS01\Labor\Projekte")!.FindingTone);
    }
}
