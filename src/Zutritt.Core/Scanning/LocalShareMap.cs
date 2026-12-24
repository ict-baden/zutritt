// SPDX-License-Identifier: MIT
using Zutritt.Core.Model;

namespace Zutritt.Core.Scanning;

/// <summary>
/// Ordnet lokale Pfade den Freigaben zu, über die sie erreichbar sind. Das können mehrere sein: zwei Freigaben auf
/// demselben Ordner oder eine auf einem Ordner darüber (D:\Daten und D:\Daten\Labor). Für die Auswertung zählen alle
/// (<see cref="Covering"/>, siehe <see cref="Analysis.AccessContext.SharesOf"/>); angezeigt wird die mit dem längsten
/// Pfad, bei gleichem Pfad die mit dem weitesten Zugriff.
/// </summary>
internal sealed class LocalShareMap
{
    // Je Pfad alle Freigaben darauf, die anzuzeigende vorn
    private readonly Dictionary<string, List<ShareRead>> _byPath = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="shares">Freigaben dieses Rechners; ohne lokalen Pfad werden sie übergangen.</param>
    /// <param name="includeAdminShares">Administrative Freigaben (C$ …) mitzählen – sonst gehörte jeder Pfad zu C$.</param>
    /// <param name="fullPath">Lokalen Pfad vollständig machen (<see cref="Platform.IScanPlatform.FullLocalPath"/>), null = ungültig.</param>
    public LocalShareMap(IEnumerable<ShareRead> shares, bool includeAdminShares, Func<string, string?> fullPath)
    {
        foreach (var read in shares)
        {
            var share = read.Share;
            if (share.LocalPath.Length == 0 || (share.IsAdminShare && !includeAdminShares)) continue;
            if (fullPath(share.LocalPath) is not { } full) continue;
            var path = WindowsPath.TrimEnd(full);
            if (!_byPath.TryGetValue(path, out var here)) _byPath[path] = here = [];
            here.Add(read);
        }
        foreach (var here in _byPath.Values) here.Sort(ByPreference);
    }

    public bool IsEmpty => _byPath.Count == 0;

    /// <summary>Freigabe, deren Pfad genau <paramref name="path"/> ist (bei mehreren die anzuzeigende).</summary>
    public ShareRead? At(string path) => _byPath.TryGetValue(path, out var here) ? here[0] : null;

    /// <summary>
    /// Alle Freigaben, über die <paramref name="path"/> erreichbar ist, die anzuzeigende zuerst (längster Pfad).
    /// Ohne C$ und ADMIN$, wenn es andere gibt (<see cref="WithoutBuiltIn"/>).
    /// </summary>
    public IReadOnlyList<ShareRead> Covering(string path)
    {
        var found = _byPath.Where(kv => WindowsPath.IsSameOrBelow(path, kv.Key))
            .OrderByDescending(kv => kv.Key.Length)
            .SelectMany(kv => kv.Value)
            .ToList();
        return WithoutBuiltIn(found, r => r.Share);
    }

    /// <summary>
    /// Administrative Freigaben mit nicht lesbaren Rechten weglassen, wenn eine gewöhnliche zum selben Ordner führt. Das sind
    /// C$, ADMIN$ und ihresgleichen: Hinein kommen nur Administratoren, und ihre unlesbaren Rechte machten sonst den Zugriff
    /// über alle anderen Freigaben unbestimmt. Selbst angelegte versteckte Freigaben („Daten$“) haben lesbare Rechte und zählen.
    /// </summary>
    internal static List<T> WithoutBuiltIn<T>(List<T> covering, Func<T, ShareInfo> share)
    {
        if (covering.Exists(s => !share(s).IsAdminShare))
            covering.RemoveAll(s => share(s) is { IsAdminShare: true, PermissionsReadable: false });
        return covering;
    }

    /// <summary>
    /// Mehrere Freigaben auf demselben Ordner: gewöhnliche vor administrativen, dann die mit dem weitesten Zugriff
    /// (nicht lesbare Rechte zählen als weitester – die Auswertung rechnet dann nur mit NTFS), dann nach Name.
    /// </summary>
    private static int ByPreference(ShareRead a, ShareRead b)
    {
        int c = a.Share.IsAdminShare.CompareTo(b.Share.IsAdminShare);
        if (c != 0) return c;
        c = Breadth(b.Share).CompareTo(Breadth(a.Share));
        return c != 0 ? c : string.Compare(a.Share.Name, b.Share.Name, StringComparison.OrdinalIgnoreCase);
    }

    private static int Breadth(ShareInfo share)
        => !share.PermissionsReadable ? int.MaxValue
           : share.Permissions.Where(p => !p.IsDeny).Select(p => (int)p.Access).DefaultIfEmpty(0).Max();
}
