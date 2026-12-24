// SPDX-License-Identifier: MIT
using Zutritt.Core.Model;
using Zutritt.Core.Resources;

namespace Zutritt.Core.Analysis;

/// <summary>
/// Namen zu SIDs, wenn zwei Läufe im Spiel sind – dieselben für die Seite „Vergleich“ und die Berichte. Ein gelöschtes Konto
/// steht im neueren Lauf noch in der Liste, aber nur als SID; wie es hieß, weiß der ältere.
/// </summary>
public static class AccountNames
{
    /// <summary>Kontoname (DOMÄNE\name); nie leer – sonst der bekannte Name (BESITZERRECHTE …) oder die SID selbst.</summary>
    public static string Account(ScanResult newer, ScanResult? older, string sid) => Find(newer, older, sid, p => p.Label);

    /// <summary>Wie <see cref="Account"/>, bevorzugt aber der Anzeigename.</summary>
    public static string Person(ScanResult newer, ScanResult? older, string sid) =>
        Find(newer, older, sid, p => p.DisplayName.Length > 0 ? p.DisplayName : p.Label);

    private static string Find(ScanResult newer, ScanResult? older, string sid, Func<Principal, string> name)
    {
        ArgumentNullException.ThrowIfNull(newer);
        var now = newer.Principals.GetValueOrDefault(sid);
        if (now is not null && IsNamed(now)) return name(now);
        if (older?.Principals.GetValueOrDefault(sid) is { } before && IsNamed(before))
            // „Gelöscht“ nur, wenn der neuere Lauf das festgestellt hat – sonst kommt das Konto dort nur nicht vor
            return now?.Kind == PrincipalKind.Verwaist ? Texts.Format(Strings.Account_Deleted, name(before)) : name(before);
        return now?.Label ?? SidCatalog.FallbackName(sid) ?? sid;
    }

    private static bool IsNamed(Principal p) =>
        p.Kind != PrincipalKind.Verwaist && !p.Label.Equals(p.Sid, StringComparison.OrdinalIgnoreCase);
}
