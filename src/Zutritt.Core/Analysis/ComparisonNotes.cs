// SPDX-License-Identifier: MIT
using System.Globalization;
using Zutritt.Core.Model;
using Zutritt.Core.Resources;

namespace Zutritt.Core.Analysis;

/// <summary>
/// Was ein Vergleich nicht sagen kann – dieselben Sätze für Oberfläche, Befehlszeile und Berichte, das Wichtigste zuerst.
/// </summary>
public static class ComparisonNotes
{
    /// <summary>Leer, wenn beide Läufe alles prüfen konnten und denselben Umfang hatten.</summary>
    public static IReadOnlyList<string> Of(ComparisonResult comparison)
    {
        ArgumentNullException.ThrowIfNull(comparison);
        var notes = new List<string>();
        if (comparison.ScopeDiffers) notes.Add(ScanScope.Describe(comparison));

        var unchecked_ = new List<string>();
        if (comparison.UncheckedFindings.Count > 0)
            unchecked_.Add(Count(comparison.UncheckedFindings.Count, Strings.Pdf_FindingCountOne, Strings.Pdf_FindingCountMany));
        if (comparison.UncheckedFolders.Count > 0)
            unchecked_.Add(Count(comparison.UncheckedFolders.Count, Strings.Pe_FolderCountOne, Strings.Pe_FolderCountMany));
        if (unchecked_.Count > 0) notes.Add(Texts.Format(Strings.Cmp_Unchecked, Texts.JoinAnd(unchecked_)));

        if (comparison.NewFindingsNotCheckedBefore > 0)
            notes.Add(Count(comparison.NewFindingsNotCheckedBefore, Strings.Cmp_NotCheckedBeforeOne, Strings.Cmp_NotCheckedBeforeMany));
        if (comparison.GroupsNotCompared.Count > 0)
            notes.Add(Count(comparison.GroupsNotCompared.Count, Strings.Cmp_GroupsNotComparedOne, Strings.Cmp_GroupsNotComparedMany));
        if (comparison.GroupsIncomplete.Count > 0)
            notes.Add(Count(comparison.GroupsIncomplete.Count, Strings.Cmp_GroupsIncompleteOne, Strings.Cmp_GroupsIncompleteMany));
        return notes;
    }

    private static string Count(int n, string one, string many) => Texts.Format(Texts.Plural(n, one, many), n.ToString("N0", CultureInfo.CurrentCulture));
}
