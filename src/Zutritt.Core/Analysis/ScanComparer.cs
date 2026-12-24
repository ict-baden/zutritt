// SPDX-License-Identifier: MIT
using Zutritt.Core.Model;

namespace Zutritt.Core.Analysis;

/// <summary>Vergleicht zwei Läufe über dieselben Ziele: Was hat sich an Rechten, Befunden und Gruppen geändert?</summary>
public static class ScanComparer
{
    /// <summary>
    /// Unterschiede von <paramref name="older"/> zu <paramref name="newer"/>.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>Ordner werden über den Pfad zugeordnet (Groß/Klein egal). Einträge über (SID, Verweigern, geerbt,
    /// Vererbung, Weitergabe); gleicher Schlüssel mit anderen Rechten = geändert. Ordner ohne gelesene Rechte werden
    /// nicht verglichen (das zeigen die Befunde ZT09). Hat nur ein Lauf den Ordner gespeichert, zählen seine eigenen Einträge
    /// gegenüber dem, was er im anderen Lauf vom nächsthöheren gespeicherten Ordner geerbt hat.</item>
    /// <item>Freigabe-Rechte über (SID, Verweigern), wo beide Läufe sie lesen konnten; neue und entfallene Freigaben nur, wenn der
    /// andere Lauf alle Freigaben des Servers aufgelistet hat (<see cref="ScanReach.ShareMissing"/>).</item>
    /// <item>Befunde über <see cref="Finding.Key"/> – verglichen werden die in den Läufen gespeicherten Befunde.</item>
    /// <item>„Behoben“ und „entfallen“ nur, wo der neuere Lauf nachsehen konnte (<see cref="ScanReach"/>). Alles andere steht in
    /// <see cref="ComparisonResult.UncheckedFindings"/> und <see cref="ComparisonResult.UncheckedFolders"/>. Neue Befunde bleiben
    /// neu, auch wo der ältere Lauf nichts prüfen konnte – lieber einen zu viel zeigen; ihre Zahl steht dabei.</item>
    /// <item>Effektive Rechte: für alle Benutzer beider Läufe auf allen gespeicherten Ordnern. Ist ein Ordner nur in
    /// einem Lauf gespeichert (z. B. weil seine Vererbung neu unterbrochen wurde), gilt im anderen Lauf, was er vom
    /// nächsthöheren gespeicherten Ordner erbt – sonst sähe jede neue Ausnahme so aus, als hätten alle Personen
    /// dort gerade erst Zugriff bekommen. Hat einer der Läufe keine Gruppen aufgelöst, werden die effektiven Rechte
    /// auf beiden Seiten ohne Gruppenmitgliedschaften verglichen (direkte Einträge, Jeder, Authentifizierte Benutzer).
    /// Ebenso zählt eine einzelne Gruppe nicht, deren Mitglieder nur in einem der Läufe vollständig lesbar waren
    /// (<see cref="ComparisonResult.GroupsNotCompared"/>).</item>
    /// <item>Mitgliedschaften für alle anderen Gruppen. Waren die Mitglieder in keinem der Läufe vollständig lesbar, zählen die
    /// gelesenen – lieber eine Änderung zu viel als eine verschweigen (<see cref="ComparisonResult.GroupsIncomplete"/>).</item>
    /// <item>Haben die Läufe einen anderen Umfang (Dateien, Tiefe, administrative Freigaben, Gruppen, Ebene für ZT06), wird nur
    /// der gemeinsame Umfang verglichen (<see cref="ScanScope.Restrict"/>); <see cref="ComparisonResult.ScopeDifferences"/>
    /// nennt die Unterschiede, damit Oberfläche und Berichte darauf hinweisen.</item>
    /// </list>
    /// </remarks>
    public static ComparisonResult Compare(ScanResult older, ScanResult newer)
    {
        ArgumentNullException.ThrowIfNull(older);
        ArgumentNullException.ThrowIfNull(newer);

        var differences = ScanScope.Differences(older.Request, newer.Request);
        var result = new ComparisonResult { Older = older, Newer = newer, ScopeDifferences = differences };
        // Auch „nur Gruppen verschieden“ schneidet zu: Die Ordner bleiben gleich (die effektiven Rechte gleicht
        // CompareAccess selbst aus), aber ZT11 (leere Gruppe) kann nur der Lauf mit aufgelösten Gruppen finden
        if (differences.Count > 0) (older, newer) = ScanScope.Restrict(older, newer);
        var oldFolders = IndexFolders(older);
        var newFolders = IndexFolders(newer);

        var oldReach = new ScanReach(older, oldFolders, newer, newFolders);
        var newReach = new ScanReach(newer, newFolders, older, oldFolders);

        CompareFolders(older, newer, oldFolders, newFolders, newReach, result);
        CompareShares(older, newer, oldReach, newReach, result);
        CompareFindings(older, newer, oldReach, newReach, result);
        FindUnreadGroups(older, newer, result);
        CompareAccess(older, newer, oldFolders, newFolders, result);
        CompareMemberships(older, newer, result);
        return result;
    }

    private static Dictionary<string, FolderNode> IndexFolders(ScanResult scan)
    {
        var index = new Dictionary<string, FolderNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in scan.Folders) index.TryAdd(PathOrder.Normalize(f.Path), f);
        return index;
    }

    // ---------- Ordner und Einträge ----------

    private static void CompareFolders(ScanResult olderScan, ScanResult newerScan, Dictionary<string, FolderNode> older,
        Dictionary<string, FolderNode> newer, ScanReach newReach, ComparisonResult result)
    {
        // Nur um nicht gespeicherte Ordner nachzubilden – dafür zählen keine Mitgliedschaften
        var oldCtx = new AccessContext(olderScan, useMembership: false);
        var newCtx = new AccessContext(newerScan, useMembership: false);
        // Was nur wegen eines Fehlers gespeichert ist und bloß erbt, ist im anderen Lauf aus gutem Grund nicht dabei
        var ownBefore = olderScan.WithOwnRights().ToHashSet();
        var ownAfter = newerScan.WithOwnRights().ToHashSet();
        foreach (var (path, node) in older.OrderBy(kv => kv.Key, PathOrder.Instance))
        {
            if (!node.PermissionsRead) continue;
            bool own = ownBefore.Contains(node);
            if (!newReach.Covers(path))
            {
                if (own) result.UncheckedFolders.Add(node.Path);
            }
            else if (newer.TryGetValue(path, out var other)) CompareAces(node, other, result.AceChanges);
            else if (own)
            {
                result.FoldersRemoved.Add(node.Path);
                // Dass er jetzt wieder erbt, steht nicht dabei: Vielleicht gibt es den Ordner gar nicht mehr
                if (newCtx.NodeAt(path, node.IsFile) is not null)
                    foreach (var ace in GroupAces(OwnEntries(node)).Values)
                        result.AceChanges.Add(new AceChange(node.Path, ChangeKind.Entfernt, ace.Sid, ace, null));
            }
        }
        foreach (var (path, node) in newer.OrderBy(kv => kv.Key, PathOrder.Instance))
        {
            if (older.ContainsKey(path) || !ownAfter.Contains(node)) continue;
            result.FoldersAdded.Add(node.Path);
            // Ohne verlässlichen Stand im älteren Lauf bleibt es beim Pfad
            if (oldCtx.NodeAt(path, node.IsFile) is not { } before) continue;
            // Unterbrochene Vererbung: Was der Ordner bisher erbte, gilt nicht mehr
            if (node.InheritanceBroken)
                foreach (var ace in GroupAces(before.Aces).Values)
                    result.AceChanges.Add(new AceChange(node.Path, ChangeKind.Entfernt, ace.Sid, ace, null));
            foreach (var ace in GroupAces(OwnEntries(node)).Values)
                result.AceChanges.Add(new AceChange(node.Path, ChangeKind.Hinzugefuegt, ace.Sid, null, ace));
        }
    }

    /// <summary>
    /// Explizite Einträge ohne ERSTELLER-Platzhalter: Was der Ordner davon geerbt hat, bildet <see cref="AccessContext.Inherit"/>
    /// nicht nach – sie sähen bei jeder unterbrochenen Vererbung neu aus, und Zugriff geben sie niemandem.
    /// </summary>
    private static IEnumerable<AceEntry> OwnEntries(FolderNode node) =>
        node.Aces.Where(a => !a.IsInherited && !SidCatalog.IsCreatorPlaceholder(a.Sid));

    private readonly record struct AceKey(string Sid, bool IsDeny, bool IsInherited, AceInheritance Inheritance, AcePropagation Propagation);

    private sealed class AceKeyComparer : IEqualityComparer<AceKey>
    {
        public static AceKeyComparer Instance { get; } = new();
        public bool Equals(AceKey x, AceKey y) =>
            x.IsDeny == y.IsDeny && x.IsInherited == y.IsInherited && x.Inheritance == y.Inheritance
            && x.Propagation == y.Propagation && string.Equals(x.Sid, y.Sid, StringComparison.OrdinalIgnoreCase);
        public int GetHashCode(AceKey k) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(k.Sid), k.IsDeny, k.IsInherited, k.Inheritance, k.Propagation);
    }

    /// <summary>Einträge je Schlüssel; mehrere Einträge mit gleichem Schlüssel wirken wie einer mit allen Rechten.</summary>
    private static Dictionary<AceKey, AceEntry> GroupAces(IEnumerable<AceEntry> aces)
    {
        var map = new Dictionary<AceKey, AceEntry>(AceKeyComparer.Instance);
        foreach (var ace in aces)
        {
            var key = new AceKey(ace.Sid, ace.IsDeny, ace.IsInherited, ace.Inheritance, ace.Propagation);
            map[key] = map.TryGetValue(key, out var existing) ? existing with { Rights = existing.Rights | ace.Rights } : ace;
        }
        return map;
    }

    private static void CompareAces(FolderNode older, FolderNode newer, List<AceChange> changes)
    {
        var before = GroupAces(older.Aces);
        var after = GroupAces(newer.Aces);
        foreach (var (key, ace) in before)
        {
            if (!after.TryGetValue(key, out var now))
                changes.Add(new AceChange(newer.Path, ChangeKind.Entfernt, ace.Sid, ace, null));
            else if (Rights.MapGeneric(now.Rights) != Rights.MapGeneric(ace.Rights))
                changes.Add(new AceChange(newer.Path, ChangeKind.Geaendert, ace.Sid, ace, now));
        }
        foreach (var (key, ace) in after)
            if (!before.ContainsKey(key))
                changes.Add(new AceChange(newer.Path, ChangeKind.Hinzugefuegt, ace.Sid, null, ace));
    }

    // ---------- Freigaben ----------

    private static void CompareShares(ScanResult older, ScanResult newer, ScanReach oldReach, ScanReach newReach, ComparisonResult result)
    {
        var before = ScanReach.IndexShares(older);
        var after = ScanReach.IndexShares(newer);
        foreach (var (unc, share) in before.OrderBy(kv => kv.Key, PathOrder.Instance))
        {
            if (after.TryGetValue(unc, out var now)) CompareShareEntries(share, now, result.ShareChanges);
            else if (newReach.ShareMissing(unc)) AddWholeShare(share, ChangeKind.Entfernt, result.ShareChanges);
        }
        foreach (var (unc, share) in after.OrderBy(kv => kv.Key, PathOrder.Instance))
            if (!before.ContainsKey(unc) && oldReach.ShareMissing(unc)) AddWholeShare(share, ChangeKind.Hinzugefuegt, result.ShareChanges);
    }

    private static void CompareShareEntries(ShareInfo older, ShareInfo newer, List<ShareChange> changes)
    {
        // War eine Seite nicht lesbar, ist nichts über Änderungen bekannt (das zeigt der Befund ZT13)
        if (!older.PermissionsReadable || !newer.PermissionsReadable) return;
        var before = GroupShareAces(older);
        var after = GroupShareAces(newer);
        foreach (var (key, ace) in before)
        {
            if (!after.TryGetValue(key, out var now))
                changes.Add(new ShareChange(newer.UncPath, ChangeKind.Entfernt, ace.Sid, ace, null));
            else if (now.Access != ace.Access)
                changes.Add(new ShareChange(newer.UncPath, ChangeKind.Geaendert, ace.Sid, ace, now));
        }
        foreach (var (key, ace) in after)
            if (!before.ContainsKey(key))
                changes.Add(new ShareChange(newer.UncPath, ChangeKind.Hinzugefuegt, ace.Sid, null, ace));
    }

    /// <summary>
    /// Einträge je Konto und Art. Stehen mehrere da, zählt der wirksame: beim Erlauben die höchste Stufe, beim Verweigern die
    /// niedrigste, ab der gesperrt ist (siehe <see cref="ShareAce"/>).
    /// </summary>
    private static Dictionary<(string Sid, bool IsDeny), ShareAce> GroupShareAces(ShareInfo share)
    {
        var map = new Dictionary<(string Sid, bool IsDeny), ShareAce>();
        foreach (var ace in share.Permissions)
        {
            var key = (ace.Sid.ToUpperInvariant(), ace.IsDeny);
            if (!map.TryGetValue(key, out var known) || (ace.IsDeny ? ace.Access < known.Access : ace.Access > known.Access)) map[key] = ace;
        }
        return map;
    }

    private static void AddWholeShare(ShareInfo share, ChangeKind kind, List<ShareChange> changes)
    {
        bool added = kind == ChangeKind.Hinzugefuegt;
        foreach (var ace in GroupShareAces(share).Values)
            changes.Add(new ShareChange(share.UncPath, kind, ace.Sid, added ? null : ace, added ? ace : null, WholeShare: true));
        if (share.Permissions.Count == 0) changes.Add(new ShareChange(share.UncPath, kind, "", null, null, WholeShare: true));
    }

    // ---------- Befunde ----------

    private static void CompareFindings(ScanResult older, ScanResult newer, ScanReach oldReach, ScanReach newReach, ComparisonResult result)
    {
        var oldKeys = older.Findings.Select(f => f.Key).ToHashSet(StringComparer.Ordinal);
        var newKeys = newer.Findings.Select(f => f.Key).ToHashSet(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in newer.Findings)
            if (!oldKeys.Contains(f.Key) && seen.Add(f.Key)) result.NewFindings.Add(f);
        seen.Clear();
        foreach (var f in older.Findings)
            if (!newKeys.Contains(f.Key) && seen.Add(f.Key)) (newReach.Covers(f) ? result.ResolvedFindings : result.UncheckedFindings).Add(f);
        result.NewFindingsNotCheckedBefore = result.NewFindings.Count(f => !oldReach.Covers(f));
    }

    // ---------- Effektive Rechte ----------

    private static void CompareAccess(ScanResult older, ScanResult newer,
        Dictionary<string, FolderNode> oldFolders, Dictionary<string, FolderNode> newFolders, ComparisonResult result)
    {
        // Hat ein Lauf keine Gruppen aufgelöst, fehlen dort alle Mitgliedschaften. Dann zählen auf beiden Seiten nur
        // direkte Einträge, Jeder und Authentifizierte Benutzer – sonst sähe jedes Gruppenrecht neu vergeben aus.
        bool membership = older.Request.ResolveGroups && newer.Request.ResolveGroups;
        // Dasselbe im Kleinen: Kennt nur ein Lauf alle Mitglieder einer Gruppe, zählt sie auf keiner Seite
        var notCompared = result.GroupsNotCompared.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var oldCtx = new AccessContext(older, membership, notCompared);
        var newCtx = new AccessContext(newer, membership, notCompared);

        var people = older.Principals.Values.Concat(newer.Principals.Values)
            .Where(p => p.Kind == PrincipalKind.Benutzer)
            .Select(p => p.Sid)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (people.Count == 0) return;

        // Wer – soweit Einträge, Besitzer und Freigaben es betreffen – dieselben SIDs im Token hat, hat auf jedem Knoten
        // dasselbe Recht. Gerechnet wird deshalb je solcher Klasse nur einmal, und auf unveränderten Ordnern nur für
        // Personen, deren Klasse sich zwischen den Läufen geändert hat. Das spart bei großen Läufen fast alles.
        var classes = new TokenClasses(RelevantSids(older, newer));
        LogonKind[] logons = [LogonKind.Local, LogonKind.Network];
        var oldClass = logons.ToDictionary(l => l, l => people.Select(sid => classes.Of(oldCtx.TokenOf(sid, l))).ToArray());
        var newClass = logons.ToDictionary(l => l, l => people.Select(sid => classes.Of(newCtx.TokenOf(sid, l))).ToArray());
        var everyone = Enumerable.Range(0, people.Count).ToArray();
        var classChanged = logons.ToDictionary(l => l, l => everyone.Where(i => oldClass[l][i] != newClass[l][i]).ToArray());
        var levelsBefore = new LevelCache(classes.Count);
        var levelsAfter = new LevelCache(classes.Count);

        // Alle in mindestens einem Lauf gespeicherten Pfade mit gelesenen Rechten
        var paths = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, node) in oldFolders) if (node.PermissionsRead) paths.TryAdd(path, node.IsFile);
        foreach (var (path, node) in newFolders) if (node.PermissionsRead) paths.TryAdd(path, node.IsFile);

        var changes = new List<AccessChange>();
        foreach (var (path, isFile) in paths)
        {
            var before = oldCtx.NodeAt(path, isFile);
            var after = newCtx.NodeAt(path, isFile);
            // Ohne verlässlichen Stand auf einer Seite (nicht lesbar, außerhalb der Ziele) lässt sich nichts sagen
            if (before is null || after is null) continue;
            var display = (newFolders.GetValueOrDefault(path) ?? oldFolders[path]).Path;

            var oldLogon = AccessContext.LogonFor(before);
            var newLogon = AccessContext.LogonFor(after);
            var candidates = SameEffect(oldCtx, before, newCtx, after) ? classChanged[newLogon] : everyone;
            if (candidates.Length == 0) continue;
            levelsBefore.Reset();
            levelsAfter.Reset();
            foreach (var i in candidates)
            {
                var sid = people[i];
                int cb = oldClass[oldLogon][i], ca = newClass[newLogon][i];
                if (!levelsBefore.TryGet(cb, out var b)) levelsBefore.Set(cb, b = EffectiveAccess.EffectiveLevel(oldCtx, before, sid));
                if (!levelsAfter.TryGet(ca, out var a)) levelsAfter.Set(ca, a = EffectiveAccess.EffectiveLevel(newCtx, after, sid));
                if (a != b) changes.Add(new AccessChange(display, sid, b, a));
            }
        }

        changes.Sort((x, y) =>
        {
            int c = PathOrder.Instance.Compare(x.Path, y.Path);
            return c != 0 ? c : StringComparer.OrdinalIgnoreCase.Compare(Label(newCtx, oldCtx, x.Sid), Label(newCtx, oldCtx, y.Sid));
        });
        result.AccessChanges.AddRange(changes);
    }

    private static string Label(AccessContext newer, AccessContext older, string sid)
    {
        var label = newer.Label(sid);
        return label == sid ? older.Label(sid) : label;
    }

    /// <summary>
    /// SIDs, von denen ein effektives Recht abhängen kann: Einträge, Besitzer (wegen BESITZERRECHTE) und
    /// Freigabe-Einträge beider Läufe. Nachgebildete Knoten tragen nur Einträge ihrer gespeicherten Vorfahren.
    /// </summary>
    private static HashSet<string> RelevantSids(ScanResult older, ScanResult newer)
    {
        var sids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var scan in new[] { older, newer })
        {
            foreach (var folder in scan.Folders)
            {
                if (!string.IsNullOrEmpty(folder.OwnerSid)) sids.Add(folder.OwnerSid);
                foreach (var ace in folder.Aces) sids.Add(ace.Sid);
            }
            foreach (var share in scan.Shares)
                foreach (var ace in share.Permissions) sids.Add(ace.Sid);
        }
        return sids;
    }

    /// <summary>
    /// Nummeriert Token nach den relevanten SIDs darin. Gleiche Nummer = gleiches Recht auf jedem Knoten, denn die
    /// Auswertung fragt das Token nur nach SIDs aus Einträgen, Besitzern und Freigaben. Gilt für beide Läufe.
    /// </summary>
    private sealed class TokenClasses(HashSet<string> relevant)
    {
        private readonly Dictionary<string, int> _ids = new(StringComparer.Ordinal);

        public int Count => _ids.Count;

        public int Of(Membership token)
        {
            var sids = token.Sids.Where(relevant.Contains).Select(s => s.ToUpperInvariant()).ToList();
            sids.Sort(StringComparer.Ordinal);
            var key = string.Join('|', sids);
            if (!_ids.TryGetValue(key, out var id)) _ids[key] = id = _ids.Count;
            return id;
        }
    }

    /// <summary>Ergebnis je Token-Klasse für den gerade betrachteten Knoten; <see cref="Reset"/> vor jedem Knoten.</summary>
    private sealed class LevelCache(int size)
    {
        private readonly int[] _stamp = new int[size];
        private readonly AccessLevel[] _level = new AccessLevel[size];
        private int _generation;

        public void Reset() => _generation++;

        public bool TryGet(int id, out AccessLevel level)
        {
            level = _level[id];
            return _stamp[id] == _generation;
        }

        public void Set(int id, AccessLevel level)
        {
            _stamp[id] = _generation;
            _level[id] = level;
        }
    }

    /// <summary>
    /// Ergeben beide Knoten für jedes Token dasselbe Recht? Gleicher Zugriffsweg, gleicher Besitzer, gleiche Einträge
    /// in gleicher Reihenfolge und gleiche Freigabe-Rechte.
    /// </summary>
    private static bool SameEffect(AccessContext oldCtx, FolderNode before, AccessContext newCtx, FolderNode after)
    {
        if (AccessContext.LogonFor(before) != AccessContext.LogonFor(after)) return false;
        if (!string.Equals(before.OwnerSid, after.OwnerSid, StringComparison.OrdinalIgnoreCase)) return false;
        if (before.Aces.Count != after.Aces.Count) return false;
        for (int i = 0; i < before.Aces.Count; i++)
        {
            AceEntry x = before.Aces[i], y = after.Aces[i];
            if (x.IsDeny != y.IsDeny || x.IsInherited != y.IsInherited || x.Inheritance != y.Inheritance
                || x.Propagation != y.Propagation || Rights.MapGeneric(x.Rights) != Rights.MapGeneric(y.Rights)
                || !string.Equals(x.Sid, y.Sid, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        var sharesBefore = oldCtx.SharesOf(before);
        var sharesAfter = newCtx.SharesOf(after);
        bool readable = AccessContext.Readable(sharesBefore);
        if (readable != AccessContext.Readable(sharesAfter)) return false;
        // Ohne (lesbare) Freigabe zählt auf beiden Seiten NTFS allein
        if (!readable) return true;
        return sharesBefore.Count == sharesAfter.Count && sharesBefore.Zip(sharesAfter).All(s => SamePermissions(s.First, s.Second));
    }

    private static bool SamePermissions(ShareInfo before, ShareInfo after) =>
        ReferenceEquals(before, after)
        || (before.Permissions.Count == after.Permissions.Count
            && before.Permissions.Zip(after.Permissions).All(p =>
                p.First.Access == p.Second.Access && p.First.IsDeny == p.Second.IsDeny
                && string.Equals(p.First.Sid, p.Second.Sid, StringComparison.OrdinalIgnoreCase)));

    // ---------- Mitgliedschaften ----------

    /// <summary>
    /// Gruppen, deren Mitglieder nicht (vollständig) bekannt sind. „Unbekannt“ heißt nicht „keine gelesen“: Bei einem Lauf über
    /// mehrere Server stehen an einer VORDEFINIERT-Gruppe die Mitglieder der Server, die geantwortet haben.
    /// </summary>
    private static void FindUnreadGroups(ScanResult older, ScanResult newer, ComparisonResult result)
    {
        // Ohne Gruppenauflösung ist jede Gruppe unbekannt – das nennt schon der Umfang
        if (!older.Request.ResolveGroups || !newer.Request.ResolveGroups) return;

        foreach (var group in newer.Principals.Values.Concat(older.Principals.Values).Where(IsGroup)
                     .DistinctBy(p => p.Sid, StringComparer.OrdinalIgnoreCase).OrderBy(p => p.Label, StringComparer.OrdinalIgnoreCase))
        {
            bool? before = Unread(older, group.Sid), after = Unread(newer, group.Sid);
            if (before != true && after != true) continue;
            (before == false || after == false ? result.GroupsNotCompared : result.GroupsIncomplete).Add(group.Sid);
        }

        // Ließ sich die Gruppe selbst nicht zuordnen (Domäne nicht erreichbar), hat auch niemand nach Mitgliedern gefragt. Null: Sie
        // kommt in diesem Lauf nicht vor, stand dort also an keinem Ordner – das ist kein fehlendes Wissen
        static bool? Unread(ScanResult scan, string sid) =>
            scan.Principals.TryGetValue(sid, out var p) ? p.MembersUnknown || p.Kind == PrincipalKind.Unbekannt : null;
    }

    private static void CompareMemberships(ScanResult older, ScanResult newer, ComparisonResult result)
    {
        // Ohne Gruppenauflösung sind alle Mitgliederlisten leer – das wäre kein echter Austritt
        if (!older.Request.ResolveGroups || !newer.Request.ResolveGroups) return;

        var notCompared = result.GroupsNotCompared.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var oldGroup in older.Principals.Values.OrderBy(p => p.Label, StringComparer.OrdinalIgnoreCase))
        {
            if (!newer.Principals.TryGetValue(oldGroup.Sid, out var newGroup)) continue;
            if (!IsGroup(oldGroup) || !IsGroup(newGroup)) continue;
            if (notCompared.Contains(newGroup.Sid)) continue;

            var before = new HashSet<string>(oldGroup.Members, StringComparer.OrdinalIgnoreCase);
            var after = new HashSet<string>(newGroup.Members, StringComparer.OrdinalIgnoreCase);
            foreach (var m in newGroup.Members.Where(m => !before.Contains(m)).Distinct(StringComparer.OrdinalIgnoreCase))
                result.MembershipChanges.Add(new MembershipChange(newGroup.Sid, m, ChangeKind.Hinzugefuegt));
            foreach (var m in oldGroup.Members.Where(m => !after.Contains(m)).Distinct(StringComparer.OrdinalIgnoreCase))
                result.MembershipChanges.Add(new MembershipChange(newGroup.Sid, m, ChangeKind.Entfernt));
        }
    }

    /// <summary>Gruppen und bekannte Prinzipale mit Mitgliedern (z. B. VORDEFINIERT\Benutzer, falls so eingeordnet).</summary>
    private static bool IsGroup(Principal p) => p.Kind is PrincipalKind.Gruppe or PrincipalKind.Bekannt;
}
