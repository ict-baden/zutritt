// SPDX-License-Identifier: MIT
namespace Zutritt.Core.Model;

/// <summary>
/// Effektives Recht eines Kontos auf einen Ordner – „wer darf hier rein“ bzw. „wo darf Max hin“.
/// </summary>
public sealed record AccessGrant
{
    public required string Path { get; init; }
    /// <summary>Das Konto, um das es geht (bei der Personen-Sicht die Person, sonst der Eintrag in der ACL).</summary>
    public required string Sid { get; init; }
    /// <summary>NTFS-Recht nach Abzug von Verweigerungen.</summary>
    public required AccessLevel Ntfs { get; init; }
    /// <summary>Über die Freigabe (Minimum aus Freigabe und NTFS), null wenn der Ordner unter keiner Freigabe liegt.</summary>
    public AccessLevel? ViaShare { get; init; }
    /// <summary>Über welche Gruppen das Recht kommt, z. B. ["LAB\QC-Team", "LAB\Labor-Alle"]. Leer = direkt.</summary>
    public IReadOnlyList<string> Via { get; init; } = [];
    /// <summary>Mindestens ein passender Verweigern-Eintrag hat Rechte entzogen.</summary>
    public bool ReducedByDeny { get; init; }
    /// <summary>
    /// Keine Person, sondern eine breite Gruppe (Jeder, Benutzer, Domänen-Benutzer …) – nur bei „Wer darf hier rein“.
    /// </summary>
    public bool IsBroad { get; init; }
    public AccessLevel Effective => ViaShare ?? Ntfs;
}

/// <summary>Unterschiede zwischen zwei Läufen über dieselben Ziele.</summary>
public sealed class ComparisonResult
{
    public required ScanResult Older { get; init; }
    public required ScanResult Newer { get; init; }

    /// <summary>
    /// Einstellungen, in denen sich die Läufe unterscheiden (z. B. nur einer mit Dateien). Nicht leer: verglichen ist
    /// nur der gemeinsame Umfang, siehe <see cref="Analysis.ScanScope"/>.
    /// </summary>
    public IReadOnlyList<Analysis.ScopeDifference> ScopeDifferences { get; init; } = [];

    /// <summary>Die Läufe hatten einen anderen Umfang – Oberfläche und Berichte weisen darauf hin.</summary>
    public bool ScopeDiffers => ScopeDifferences.Count > 0;

    /// <summary>
    /// Geänderte Einträge. Bei Ordnern, die nur ein Lauf gespeichert hat, die eigenen Einträge gegenüber dem, was der Ordner im
    /// anderen Lauf geerbt hat – sofern sich das sagen lässt.
    /// </summary>
    public List<AceChange> AceChanges { get; } = [];
    /// <summary>Geänderte Freigabe-Rechte sowie neue und entfallene Freigaben.</summary>
    public List<ShareChange> ShareChanges { get; } = [];
    /// <summary>Ordner, die neu eigene Rechte haben bzw. keine mehr haben.</summary>
    public List<string> FoldersAdded { get; } = [];
    public List<string> FoldersRemoved { get; } = [];
    public List<Finding> NewFindings { get; } = [];
    public List<Finding> ResolvedFindings { get; } = [];
    /// <summary>
    /// Befunde des älteren Laufs, die im neueren fehlen, weil er dort nichts prüfen konnte (Ziel nicht erreichbar, Ordner oder
    /// Freigabe nicht lesbar, Konto nicht zuzuordnen) – weder behoben noch bestätigt.
    /// </summary>
    public List<Finding> UncheckedFindings { get; } = [];
    /// <summary>Ordner mit eigenen Rechten im älteren Lauf, an denen der neuere aus demselben Grund nicht nachsehen konnte.</summary>
    public List<string> UncheckedFolders { get; } = [];
    /// <summary>So viele der <see cref="NewFindings"/> liegen dort, wo der ältere Lauf nichts prüfen konnte – sie können älter sein.</summary>
    public int NewFindingsNotCheckedBefore { get; set; }
    /// <summary>
    /// Gruppen (SIDs), deren Mitglieder nur in einem der Läufe vollständig lesbar waren. Rechte über sie sind nicht verglichen:
    /// Sonst sähe es aus, als hätten Mitglieder ihren Zugriff verloren oder gerade bekommen.
    /// </summary>
    public List<string> GroupsNotCompared { get; } = [];
    /// <summary>
    /// Gruppen (SIDs), deren Mitglieder in keinem der Läufe vollständig lesbar waren (etwa VORDEFINIERT\Administratoren mehrerer
    /// Server, von denen einer seine Konten nie hergibt). Verglichen sind nur die gelesenen Mitglieder.
    /// </summary>
    public List<string> GroupsIncomplete { get; } = [];
    /// <summary>Wer irgendwo mehr bzw. weniger darf als vorher (effektiv, nach Gruppenauflösung).</summary>
    public List<AccessChange> AccessChanges { get; } = [];
    /// <summary>Gruppenmitgliedschaften, die dazugekommen oder weggefallen sind.</summary>
    public List<MembershipChange> MembershipChanges { get; } = [];

    /// <summary>Alles, was die Kachel „ACL- und Ordneränderungen“ auflistet.</summary>
    public int AclAndFolderChanges => AceChanges.Count + ShareChanges.Count + FoldersAdded.Count + FoldersRemoved.Count;

    /// <summary>Hat sich etwas geändert? Was nicht verglichen werden konnte, zählt nicht (siehe <see cref="Analysis.ComparisonNotes"/>).</summary>
    public bool HasChanges => AclAndFolderChanges + NewFindings.Count + ResolvedFindings.Count + AccessChanges.Count + MembershipChanges.Count > 0;
}

public enum ChangeKind { Hinzugefuegt, Entfernt, Geaendert }

public sealed record AceChange(string Path, ChangeKind Kind, string Sid, AceEntry? Before, AceEntry? After);

/// <param name="Share">UNC-Pfad der Freigabe.</param>
/// <param name="Sid">Konto des Eintrags, leer bei einer neuen oder entfallenen Freigabe ohne (lesbare) Einträge.</param>
/// <param name="WholeShare">Die ganze Freigabe ist neu bzw. weg – je Eintrag eine Änderung.</param>
public sealed record ShareChange(string Share, ChangeKind Kind, string Sid, ShareAce? Before, ShareAce? After, bool WholeShare = false);

public sealed record AccessChange(string Path, string Sid, AccessLevel Before, AccessLevel After);

public sealed record MembershipChange(string GroupSid, string MemberSid, ChangeKind Kind);

/// <summary>Kurzinfo für die Liste der gespeicherten Läufe.</summary>
/// <param name="Folders">Gespeicherte Ordner (Wurzeln, eigene Rechte, Fehler) – nicht alle geprüften.</param>
/// <param name="FoldersVisited">Alle geprüften Ordner, wie <see cref="ScanResult.FoldersVisited"/>.</param>
public sealed record ScanSummary(long Id, DateTimeOffset StartedAt, string Targets, int Folders, int Findings, int HighFindings, string ScannedBy,
    long FoldersVisited = 0);

/// <summary>Beschreibung einer Prüfregel für Oberfläche, Bericht und Doku.</summary>
public sealed record RuleInfo(string Id, Severity Severity, string Title, string Explanation, string Recommendation);
