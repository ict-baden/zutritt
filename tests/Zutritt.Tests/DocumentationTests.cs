// SPDX-License-Identifier: MIT
using System.Text.RegularExpressions;

namespace Zutritt.Tests;

/// <summary>Was in der Doku mit jeder Version still veraltet.</summary>
public sealed partial class DocumentationTests
{
    [GeneratedRegex(@"Zutritt-\d+\.\d+\.\d+[^\s`]*\.(msi|zip|json)")]
    private static partial Regex VersionedFile();

    [Fact]
    public void README_nennt_keine_Datei_einer_bestimmten_Version()
    {
        // Den Befehl mit „Zutritt-0.1.1-x64.msi“ gab es noch bei 1.0.0 zum Kopieren: die Datei liegt in keinem aktuellen Release
        var found = VersionedFile().Matches(File.ReadAllText(Path.Combine(RepositoryRoot(), "README.md"))).Select(m => m.Value).ToList();
        Assert.True(found.Count == 0, "README.md: „Zutritt-<version>-…“ statt " + string.Join(", ", found));
    }

    /// <summary>Vom Testordner aus nach oben bis zur Zutritt.sln.</summary>
    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Zutritt.sln"))) return dir.FullName;
        throw new InvalidOperationException("Zutritt.sln nicht gefunden – der Test läuft außerhalb des Repos.");
    }
}
