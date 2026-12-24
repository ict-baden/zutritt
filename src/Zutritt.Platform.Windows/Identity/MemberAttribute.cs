// SPDX-License-Identifier: MIT
using System.Globalization;
using Zutritt.Core.Identity;
using Zutritt.Core.Resources;

namespace Zutritt.Platform.Windows.Identity;

/// <summary>
/// Das Attribut „member“ einer AD-Gruppe, so wie der Domänencontroller es liefert: in Bereichen zu höchstens 1.500 Werten
/// und als erweiterte DN, in der die SID schon steht. Damit lassen sich auch Mitglieder aus vertrauten Domänen lesen, ohne
/// diese Domänen zu fragen. Nur das Zerlegen – die LDAP-Abfrage selbst macht <see cref="ActiveDirectoryDirectory"/>.
/// </summary>
internal static class MemberAttribute
{
    /// <summary>
    /// SID aus einer erweiterten DN: „&lt;GUID=…&gt;;&lt;SID=S-1-5-21-…&gt;;CN=Muster\, Max,OU=Labor,DC=contoso,DC=com“.
    /// Null, wenn das Mitglied keine hat (z. B. ein Kontakt).
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Keine erweiterte DN oder eine SID in unbekannter Form. Solche Mitglieder still auszulassen ergäbe eine zu kurze Liste.
    /// </exception>
    public static string? SidOf(string extendedDn)
    {
        if (!extendedDn.StartsWith('<')) throw new InvalidOperationException(Strings.Ad_MembersUnexpected);
        // Nur im Vorspann suchen – im Namen danach darf alles stehen, auch „;<SID=…>“
        var rest = extendedDn.AsSpan();
        while (rest.StartsWith("<"))
        {
            int end = rest.IndexOf('>');
            if (end < 0) break;
            var part = rest[1..end];
            if (part.StartsWith("SID=", StringComparison.OrdinalIgnoreCase))
            {
                var sid = part[4..].ToString();
                return SidText.IsValid(sid) ? SidText.Normalize(sid) : throw new InvalidOperationException(Strings.Ad_MembersUnexpected);
            }
            rest = rest[(end + 1)..].TrimStart(';');
        }
        return null;
    }

    /// <summary>
    /// Alle Werte, Bereich für Bereich: Der Domänencontroller antwortet auf „member;range=0-*“ mit „member;range=0-1499“, solange
    /// noch welche folgen, und beim letzten Bereich mit „…-*“.
    /// </summary>
    /// <param name="read">Liest das Attribut mit dem genannten Bereich; null, wenn es dort keine Werte gibt.</param>
    public static List<string> ReadAll(Func<string, (string Name, IReadOnlyList<string> Values)?> read)
    {
        var all = new List<string>();
        int start = 0;
        while (read(string.Create(CultureInfo.InvariantCulture, $"member;range={start}-*")) is { } page)
        {
            all.AddRange(page.Values);
            if (NextStart(page.Name) is not { } next) break;
            // Ein Server, der immer denselben Bereich liefert, darf den Lauf nicht in einer Schleife halten
            if (next <= start) throw new InvalidOperationException(Strings.Ad_MembersUnexpected);
            start = next;
        }
        return all;
    }

    /// <summary>Anfang des nächsten Bereichs („member;range=0-1499“ → 1500), null beim letzten („…-*“ oder ohne Bereich).</summary>
    internal static int? NextStart(string attributeName)
    {
        int range = attributeName.IndexOf(";range=", StringComparison.OrdinalIgnoreCase);
        if (range < 0) return null;
        var end = attributeName.AsSpan(attributeName.LastIndexOf('-') + 1);
        if (end is "*") return null;
        return int.TryParse(end, NumberStyles.None, CultureInfo.InvariantCulture, out int last) && last < int.MaxValue
            ? last + 1
            : throw new InvalidOperationException(Strings.Ad_MembersUnexpected);
    }
}
