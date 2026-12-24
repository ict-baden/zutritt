// SPDX-License-Identifier: MIT
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Zutritt.Core.Model;
using Zutritt.Core.Resources;

namespace Zutritt.UI;

/// <summary>
/// Das Formular „Neuer Scan“, so wie es in den Feldern steht. Beide Richtungen an einer Stelle, damit sie zusammenpassen: aus den
/// Feldern ein Auftrag, und aus dem Auftrag eines früheren Laufs wieder die Felder.
/// </summary>
internal sealed record ScanForm(string Targets, bool IncludeFiles, bool ResolveGroups, bool SkipAdminShares, string MaxDepth, string DeepFrom)
{
    /// <summary>Unberührtes Formular: keine Ziele, sonst die Vorgaben von <see cref="ScanRequest"/>.</summary>
    public static ScanForm Empty { get; } = Of(new ScanRequest { Targets = [] });

    public static ScanForm Of(ScanRequest request) => new(
        string.Join(Environment.NewLine, request.Targets ?? []),
        request.IncludeFiles,
        request.ResolveGroups,
        request.SkipAdminShares,
        request.MaxDepth?.ToString(CultureInfo.CurrentCulture) ?? "",
        request.DeepInheritanceBreakDepth.ToString(CultureInfo.CurrentCulture));

    /// <summary>Auftrag aus den Feldern; false mit einem Satz für die Zeile unter dem Formular, wenn eine Angabe fehlt oder nicht stimmt.</summary>
    public bool TryBuild([NotNullWhen(true)] out ScanRequest? request, out string problem)
    {
        request = null;
        problem = "";
        var targets = Targets.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (targets.Count == 0)
        {
            problem = Strings.Ov_NeedTarget;
            return false;
        }

        int? maxDepth = null;
        if (MaxDepth.Trim() is { Length: > 0 } depthText)
        {
            if (!int.TryParse(depthText, out var d) || d < 0)
            {
                problem = Strings.Ov_BadDepth;
                return false;
            }
            maxDepth = d;
        }
        if (!int.TryParse(DeepFrom.Trim(), out var deep) || deep < 1)
        {
            problem = Strings.Ov_BadDeepFrom;
            return false;
        }

        request = new ScanRequest
        {
            Targets = targets,
            IncludeFiles = IncludeFiles,
            ResolveGroups = ResolveGroups,
            SkipAdminShares = SkipAdminShares,
            MaxDepth = maxDepth,
            DeepInheritanceBreakDepth = deep,
        };
        return true;
    }
}
