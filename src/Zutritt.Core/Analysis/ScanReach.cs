// SPDX-License-Identifier: MIT
using System.Globalization;
using Zutritt.Core.Identity;
using Zutritt.Core.Localization;
using Zutritt.Core.Model;
using Zutritt.Core.Resources;
using Zutritt.Core.Storage;

namespace Zutritt.Core.Analysis;

/// <summary>
/// Was ein Lauf wirklich prüfen konnte. Fehlt darin ein Befund oder ein Ordner, den ein anderer Lauf kennt, heißt das nur
/// dann „weg“, wenn dieser Lauf dort nachgesehen hat – ein Server, der nicht antwortet, behebt nichts.
/// </summary>
/// <remarks>
/// Grundlage sind nur gespeicherte Angaben (Ordner mit Fehler, <see cref="ScanResult.Errors"/>, Kontoart, lesbare
/// Freigabe-Rechte): Verglichen werden auch Läufe früherer Versionen. Im Zweifel gilt etwas als nicht geprüft.
/// </remarks>
internal sealed class ScanReach
{
    /// <summary>Hinweis an einem nicht verfolgten Verweis in jeder Sprache – gespeicherte Texte bleiben in der ihres Scans.</summary>
    private static readonly Lazy<HashSet<string>> LinkNotes = new(() => UiLanguage.Supported
        .Select(code => Strings.ResourceManager.GetString(nameof(Strings.Scan_LinkNotFollowed), CultureInfo.GetCultureInfo(code)) ?? "")
        .Where(note => note.Length > 0).ToHashSet(StringComparer.Ordinal));

    private readonly ScanResult _scan;
    private readonly ScanResult _other;
    private readonly Dictionary<string, FolderNode> _folders;
    private readonly Dictionary<string, FolderNode> _otherFolders;
    private readonly Dictionary<string, ShareInfo> _shares;
    private readonly Dictionary<string, ShareInfo> _otherShares;
    private readonly HashSet<string> _errors;
    private readonly List<string> _targets;
    private readonly Dictionary<string, bool> _shareLookedUp = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _shareListMissing = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="scan">Der Lauf, der nachgesehen haben soll.</param>
    /// <param name="folders">Seine Ordner nach Pfad (<see cref="PathOrder.Normalize"/>).</param>
    /// <param name="other">Der andere Lauf, aus dem die Befunde und Ordner stammen.</param>
    /// <param name="otherFolders">Dessen Ordner nach Pfad.</param>
    public ScanReach(ScanResult scan, Dictionary<string, FolderNode> folders, ScanResult other, Dictionary<string, FolderNode> otherFolders)
    {
        _scan = scan;
        _other = other;
        _folders = folders;
        _otherFolders = otherFolders;
        _shares = IndexShares(scan);
        _otherShares = IndexShares(other);
        _errors = new HashSet<string>(scan.Errors.Select(e => PathOrder.Normalize(WindowsPath.WithBackslashes(e.Path.Trim()))),
            StringComparer.OrdinalIgnoreCase);
        _targets = scan.Request.Targets.Select(TargetSet.Normalize).Where(t => t.Length > 0).ToList();
    }

    /// <summary>Freigaben eines Laufs nach UNC-Pfad (<see cref="PathOrder.Normalize"/>).</summary>
    internal static Dictionary<string, ShareInfo> IndexShares(ScanResult scan)
    {
        var index = new Dictionary<string, ShareInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var share in scan.Shares) index.TryAdd(PathOrder.Normalize(share.UncPath), share);
        return index;
    }

    // ---------- Ordner ----------

    /// <summary>
    /// Hat der Lauf an diesem Pfad nachgesehen? Es zählt der nächste gespeicherte Ordner an oder über dem Pfad: Am Pfad selbst
    /// genügen gelesene Rechte; darüber darf kein Fehler stehen, sonst kam der Scan womöglich nicht bis hierher.
    /// </summary>
    public bool Covers(string path)
    {
        path = PathOrder.Normalize(path);
        for (var p = path; p is not null; p = PathOrder.Parent(p))
        {
            bool self = ReferenceEquals(p, path);
            if (_folders.TryGetValue(p, out var node) && (self || !node.IsFile)) return self ? node.PermissionsRead : node.Error is null;
            if (_errors.Contains(p)) return self && IsSameLink(p);
        }
        if (IsPath(path)) return InsideTargets(path) && !Unreached(path);
        // Server, Domäne oder Gruppe: Danach fragt ein Lauf nur, wenn er überhaupt Rechte gelesen hat
        return _scan.Folders.Exists(f => f.PermissionsRead);
    }

    /// <summary>
    /// Ein Fehler an einem Ordner, der nicht gespeichert ist: Das ist ein Verweis, den der Lauf nicht verfolgt hat. Seine eigenen
    /// Rechte hat er dabei gelesen, sie sind nur geerbt. War dort auch im anderen Lauf ein Verweis, ist damit alles geprüft; ein
    /// gewöhnlicher Ordner von damals liegt jetzt womöglich dahinter, dort hat niemand nachgesehen.
    /// </summary>
    private bool IsSameLink(string path) =>
        _otherFolders.TryGetValue(path, out var node) && node is { PermissionsRead: true, Error: { } note } && LinkNotes.Value.Contains(note);

    /// <summary>Kein Ordner an oder über dem Pfad im Lauf: Ist die Freigabe weg, oder war sie nur nicht zu sehen?</summary>
    private bool Unreached(string path)
    {
        if (WindowsPath.IsUnc(path)) return ShareListMissing(WindowsPath.Server(WindowsPath.Segments(path)[0]));
        // „.“: Freigabeliste dieses Rechners nicht lesbar, oder von einer Freigabe nur der lokale Pfad nicht
        return _errors.Contains(".") || _otherShares.Any(s => s.Value.LocalPath.Length > 0 && _errors.Contains(s.Key)
            && WindowsPath.IsSameOrBelow(path, WindowsPath.TrimEnd(s.Value.LocalPath)));
    }

    /// <summary>
    /// War die Freigabeliste dieses Servers (\\server) nicht lesbar? Ein Fehler an seinem Pfad allein sagt das nicht: Dort stehen
    /// auch Hinweise zu seiner Kontendatenbank. Nach der Liste fragt ein Lauf nur mit \\server als Ziel, und war sie lesbar, hat
    /// jede Freigabe daraus eine Wurzel – auch die nicht erreichbaren. Einzeln genannte Freigaben haben ihre Wurzel auch ohne Liste.
    /// </summary>
    private bool ShareListMissing(string server)
    {
        if (_shareListMissing.TryGetValue(server, out var known)) return known;
        bool missing = _errors.Contains(server)
            && (_targets.Count == 0 || _targets.Exists(t => IsWholeServer(t) && SameServer(t, server)))
            && !_scan.Folders.Exists(f => f.IsRoot && WindowsPath.IsUnc(f.Path) && SameServer(f.Path, server) && !_targets.Contains(TargetSet.Normalize(f.Path)));
        return _shareListMissing[server] = missing;
    }

    /// <summary>Liegt der Pfad unter einem Ziel des Laufs? Sonst (frei gewählter Lauf mit anderen Zielen) hat er dort nie nachgesehen.</summary>
    private bool InsideTargets(string path) => _targets.Count == 0 || _targets.Exists(t =>
    {
        if (t == ".") return !WindowsPath.IsUnc(path) || IsScanningMachine(path);
        if (IsWholeServer(t)) return WindowsPath.IsUnc(path) && SameServer(t, path);
        return WindowsPath.IsSameOrBelow(path, t);
    });

    private static bool IsWholeServer(string target) => WindowsPath.IsUnc(target) && WindowsPath.Segments(target).Length == 1;

    private static bool SameServer(string a, string b) =>
        string.Equals(MachineNames.ServerOfPath(a), MachineNames.ServerOfPath(b), StringComparison.OrdinalIgnoreCase);

    private bool IsScanningMachine(string unc) =>
        MachineNames.ServerOfPath(unc) is not { } server || server.Equals(_scan.Machine, StringComparison.OrdinalIgnoreCase);

    /// <summary>Pfad eines Ordners – Befunde ZT09 nennen als „Pfad“ auch Server, Domänen und Gruppen.</summary>
    private static bool IsPath(string path) => WindowsPath.IsUnc(path)
        ? WindowsPath.Segments(path).Length >= 2
        : path.Length >= 3 && path[1] == ':' && path[2] == WindowsPath.Separator;

    // ---------- Befunde ----------

    /// <summary>
    /// Hätte der Lauf diesen Befund des anderen Laufs melden können, wenn es ihn noch gäbe? Nein, wenn er am Ordner oder an der
    /// Freigabe nicht nachsehen konnte – oder wenn der Eintrag noch dasteht und nur das Konto dahinter nicht mehr prüfbar war.
    /// </summary>
    public bool Covers(Finding finding)
    {
        var path = PathOrder.Normalize(finding.Path);
        var (share, folder) = Concerns(finding, path);
        return (!share || CoversShare(finding, path)) && (!folder || CoversEntry(finding, path));
    }

    /// <summary>
    /// Bezieht sich der Befund auf die Freigabe, auf den Ordner oder beides? Bei einer Wurzel haben beide denselben Pfad;
    /// ZT04 und ZT15 gibt es für Einträge des Ordners und der Freigabe.
    /// </summary>
    private (bool Share, bool Folder) Concerns(Finding finding, string path)
    {
        if (finding.RuleId is FindingRules.ShareEveryone or FindingRules.ShareUnreadable) return (true, false);
        if (finding.RuleId is not (FindingRules.Orphaned or FindingRules.NonCanonical)) return (false, true);
        bool share = _otherShares.TryGetValue(path, out var info) && Names(info, finding.Sid);
        return (share, !share || (_otherFolders.TryGetValue(path, out var node) && Names(node, finding.Sid)));
    }

    private bool CoversShare(Finding finding, string unc)
    {
        if (!_shares.TryGetValue(unc, out var share)) return ShareLookedUp(unc);
        if (!share.PermissionsReadable) return false;
        return finding.RuleId != FindingRules.Orphaned || !Names(share, finding.Sid) || !Unverified(finding.Sid);
    }

    /// <summary>
    /// Die Freigabe fehlt im Lauf: Gibt es sie wirklich nicht? Sicher nur, wenn er alle Freigaben ihres Servers aufgelistet hat
    /// (\\server oder „.“). Bei einem Ordner als Ziel kennt er nur die, die dorthin führen, Läufe vor 1.1.0 sogar nur eine davon.
    /// </summary>
    public bool ShareMissing(string unc) =>
        _targets.Exists(t => t == "." ? IsScanningMachine(unc) : IsWholeServer(t) && SameServer(t, unc)) && ShareLookedUp(unc);

    /// <summary>
    /// Die Freigabe fehlt im Lauf: wirklich weg? Nicht, wenn die Freigabeliste nicht lesbar war oder der Lauf keinen der Ordner
    /// erreicht hat, die der andere über sie gelesen hat.
    /// </summary>
    private bool ShareLookedUp(string unc)
    {
        if (_shareLookedUp.TryGetValue(unc, out var known)) return known;
        bool lookedUp;
        if (_errors.Contains(unc) || Unreached(unc)) lookedUp = false;
        else if (IsScanningMachine(unc) && (_errors.Contains(".") || _errors.Contains(_scan.Machine))) lookedUp = false;
        else
        {
            var folders = _other.Folders.Where(f => f.ShareUnc is { } s && PathOrder.Normalize(s).Equals(unc, StringComparison.OrdinalIgnoreCase)).ToList();
            lookedUp = folders.Count == 0 || folders.Exists(f => Covers(f.Path));
        }
        return _shareLookedUp[unc] = lookedUp;
    }

    private bool CoversEntry(Finding finding, string path)
    {
        if (!Covers(path)) return false;
        // Nicht mehr gespeichert: Der Ordner erbt nur noch oder ist weg – der Eintrag also auch
        if (!_folders.TryGetValue(path, out var node)) return true;
        switch (finding.RuleId)
        {
            case FindingRules.InheritanceDiffers:
                // Ob ein Ordner richtig erbt, weiß der Scanner nur mit lesbarem Elternordner und nie bei einer Wurzel
                return node.Error is null && !node.IsRoot
                    && !(PathOrder.Parent(path) is { } parent && _folders.TryGetValue(parent, out var above) && above.Error is not null);
            case FindingRules.OwnerIsUser:
                return !IsOwner(node, finding.Sid) || !Unverified(finding.Sid);
            case FindingRules.Orphaned:
                return !Names(node, finding.Sid) || !Unverified(finding.Sid);
            case FindingRules.DirectUser or FindingRules.DisabledAccount:
                return !HasEntry(node, finding.Sid) || !Unverified(finding.Sid);
            case FindingRules.EmptyGroup:
                return !HasEntry(node, finding.Sid) || !(Unverified(finding.Sid) || MembersUnknown(finding.Sid));
            default:
                return true;
        }
    }

    /// <summary>Das Konto ließ sich in diesem Lauf nicht zuordnen – ob es eine Person, deaktiviert oder gelöscht ist, weiß er nicht.</summary>
    private bool Unverified(string? sid) =>
        sid is not null && (!_scan.Principals.TryGetValue(sid, out var p) || p.Kind == PrincipalKind.Unbekannt);

    private bool MembersUnknown(string? sid) => sid is not null && _scan.Principals.TryGetValue(sid, out var p) && p.MembersUnknown;

    /// <summary>Steht das Konto am Ordner – als eigener Eintrag oder als Besitzer?</summary>
    private static bool Names(FolderNode node, string? sid) => IsOwner(node, sid) || HasEntry(node, sid);

    private static bool HasEntry(FolderNode node, string? sid) =>
        node.Aces.Exists(a => !a.IsInherited && a.Sid.Equals(sid, StringComparison.OrdinalIgnoreCase));

    private static bool IsOwner(FolderNode node, string? sid) => node.OwnerSid.Equals(sid, StringComparison.OrdinalIgnoreCase);

    private static bool Names(ShareInfo share, string? sid) =>
        share.Permissions.Exists(a => a.Sid.Equals(sid, StringComparison.OrdinalIgnoreCase));
}
