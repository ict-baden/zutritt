// SPDX-License-Identifier: MIT
using Zutritt.Core.Resources;

namespace Zutritt.Core.Model;

/// <summary>
/// Vereinfachte Rechtestufe, wie sie Menschen lesen: aufsteigend geordnet, damit sich
/// „mindestens Ändern“ als Vergleich schreiben lässt.
/// </summary>
public enum AccessLevel
{
    Keine = 0,
    /// <summary>Nur Ordner auflisten bzw. Attribute lesen, kein Dateiinhalt.</summary>
    Auflisten = 1,
    Lesen = 2,
    /// <summary>Lesen plus Schreiben, aber kein Löschen (z. B. Ablage „nur hinzufügen“).</summary>
    Schreiben = 3,
    /// <summary>Lesen, Schreiben, Löschen – oder Löschen ohne Schreiben: Auch damit gehen Daten verloren.</summary>
    Aendern = 4,
    /// <summary>Darf zusätzlich Berechtigungen ändern oder Besitz übernehmen.</summary>
    Vollzugriff = 5,
}

/// <summary>Freigabe-Berechtigung (SMB), unabhängig von den NTFS-Rechten.</summary>
public enum ShareAccess
{
    Keine = 0,
    Lesen = 1,
    Aendern = 2,
    Vollzugriff = 3,
}

public static class Rights
{
    private const FileRights ReadMask =
        FileRights.ReadData | FileRights.ReadExtendedAttributes | FileRights.ReadAttributes | FileRights.ReadPermissions;
    private const FileRights WriteMask =
        FileRights.WriteData | FileRights.AppendData | FileRights.WriteExtendedAttributes | FileRights.WriteAttributes;

    /// <summary>
    /// Ordnet eine NTFS-Rechtemaske einer <see cref="AccessLevel"/> zu. Generische Rechte
    /// (GENERIC_ALL usw., z. B. bei CREATOR OWNER) werden vorher in Dateirechte übersetzt. Löschrecht ohne Schreibrecht zählt
    /// als „Ändern“: Als „Lesen“ oder „Kein Zugriff“ sähe es nach weniger aus, als möglich ist.
    /// </summary>
    public static AccessLevel ToLevel(FileRights rights)
    {
        rights = MapGeneric(rights);
        if ((rights & (FileRights.ChangePermissions | FileRights.TakeOwnership)) != 0) return AccessLevel.Vollzugriff;
        if ((rights & (FileRights.Delete | FileRights.DeleteSubdirectoriesAndFiles)) != 0) return AccessLevel.Aendern;
        if (CanWrite(rights)) return AccessLevel.Schreiben;
        if ((rights & FileRights.ReadData) != 0) return AccessLevel.Lesen;
        if ((rights & ReadMask) != 0 || (rights & FileRights.Traverse) != 0) return AccessLevel.Auflisten;
        return AccessLevel.Keine;
    }

    /// <summary>Darf mit dieser Maske Daten schreiben oder anhängen – unterscheidet „Ändern“ von bloßem Löschrecht.</summary>
    internal static bool CanWrite(FileRights rights) => (MapGeneric(rights) & (FileRights.WriteData | FileRights.AppendData)) != 0;

    /// <summary>GENERIC_*-Bits (oberes Byte) in konkrete Dateirechte übersetzen.</summary>
    public static FileRights MapGeneric(FileRights rights)
    {
        var raw = (uint)rights;
        const uint GenericRead = 0x80000000, GenericWrite = 0x40000000, GenericExecute = 0x20000000, GenericAll = 0x10000000;
        var mapped = rights & (FileRights)0x0FFFFFFF;
        if ((raw & GenericAll) != 0) mapped |= FileRights.FullControl;
        if ((raw & GenericRead) != 0) mapped |= FileRights.Read;
        if ((raw & GenericWrite) != 0) mapped |= FileRights.Write;
        if ((raw & GenericExecute) != 0) mapped |= FileRights.ExecuteFile | FileRights.ReadAttributes | FileRights.Synchronize;
        return mapped;
    }

    public static string Label(AccessLevel level) => level switch
    {
        AccessLevel.Vollzugriff => Strings.Rights_FullControl,
        AccessLevel.Aendern => Strings.Rights_Modify,
        AccessLevel.Schreiben => Strings.Rights_Write,
        AccessLevel.Lesen => Strings.Rights_Read,
        AccessLevel.Auflisten => Strings.Rights_List,
        _ => Strings.Rights_None,
    };

    /// <summary>Stufe der Freigabe-Berechtigung, benannt wie im Windows-Dialog (englisch „Change“, nicht „Modify“).</summary>
    public static string Label(ShareAccess access) => access switch
    {
        ShareAccess.Vollzugriff => Strings.Share_FullControl,
        ShareAccess.Aendern => Strings.Share_Change,
        ShareAccess.Lesen => Strings.Share_Read,
        _ => Strings.Rights_None,
    };

    /// <summary>
    /// Recht eines NTFS-Eintrags für Menschen. Erlauben: die Stufe, also was jemand höchstens kann. Verweigern: was
    /// gesperrt ist (<see cref="Parts"/>) – die Stufe taugt dafür nicht, „nur Löschen verweigert“ hieße sonst „Kein Zugriff“,
    /// „Berechtigungen ändern verweigert“ hieße „Vollzugriff“. Erlauben-Einträge ohne ganze Stufe nennen ihre Einzelrechte,
    /// ebenso Löschrecht ohne Schreibrecht („Lesen, Löschen“) – „Ändern“ wäre für den Eintrag zu viel gesagt.
    /// </summary>
    public static string EntryLabel(FileRights rights, bool isDeny)
    {
        var level = ToLevel(rights);
        bool whole = level != AccessLevel.Keine && (level != AccessLevel.Aendern || CanWrite(rights));
        return !isDeny && whole ? Label(level) : string.Join(", ", Parts(rights));
    }

    /// <summary>
    /// Die Rechte einer Maske in Worten: ganze Stufen wie in der Windows-Oberfläche („Vollzugriff“, „Ändern“), sonst die
    /// enthaltenen Teile („Lesen“, „Schreiben“, „Löschen“, „Berechtigungen ändern“ …), bei reinen Kleinigkeiten genau diese.
    /// </summary>
    public static IReadOnlyList<string> Parts(FileRights rights)
    {
        const FileRights Full = FileRights.FullControl & ~FileRights.Synchronize;
        const FileRights Modify = FileRights.Modify & ~FileRights.Synchronize;
        var mask = MapGeneric(rights) & ~FileRights.Synchronize;
        bool Has(FileRights r) => (mask & r) != 0;

        if ((mask & Full) == Full) return [Strings.Rights_FullControl];
        var parts = new List<string>();
        if ((mask & Modify) == Modify) parts.Add(Strings.Rights_Modify);
        else
        {
            if (Has(FileRights.ReadData)) parts.Add(Strings.Rights_Read);
            if (Has(FileRights.WriteData | FileRights.AppendData)) parts.Add(Strings.Rights_Write);
            if (Has(FileRights.Delete)) parts.Add(Strings.Rights_Delete);
        }
        if (Has(FileRights.DeleteSubdirectoriesAndFiles)) parts.Add(Strings.Rights_DeleteChildren);
        if (Has(FileRights.ChangePermissions)) parts.Add(Strings.Rights_ChangePermissions);
        if (Has(FileRights.TakeOwnership)) parts.Add(Strings.Rights_TakeOwnership);
        if (parts.Count == 0)
        {
            // Nur Kleinigkeiten – dann genau diese nennen
            if (Has(FileRights.ExecuteFile)) parts.Add(Strings.Rights_Traverse);
            if (Has(FileRights.ReadAttributes | FileRights.ReadExtendedAttributes)) parts.Add(Strings.Rights_ReadAttributes);
            if (Has(FileRights.WriteAttributes | FileRights.WriteExtendedAttributes)) parts.Add(Strings.Rights_WriteAttributes);
            if (Has(FileRights.ReadPermissions)) parts.Add(Strings.Rights_ReadPermissions);
        }
        if (parts.Count == 0) parts.Add(Strings.Rights_Synchronize);
        return parts;
    }

    /// <summary>
    /// Was ein Verweigern-Eintrag der Freigabe sperrt. <see cref="ShareAce.Access"/> nennt bei Verweigerungen die Stufe,
    /// <b>ab der</b> gesperrt ist – „Verweigern Lesen“ läse sich wie „nur Lesen gesperrt“, gemeint ist aber alles.
    /// Deshalb wird ausgeschrieben, was nicht mehr geht: „Verweigert: alles (ab Lesen)“, „Verweigert: Ändern und
    /// Vollzugriff (ab Ändern)“ (Lesen bleibt möglich), „Verweigert: Vollzugriff“ (Ändern bleibt möglich).
    /// </summary>
    public static string DenyLabel(ShareAccess deniedFrom) => deniedFrom switch
    {
        ShareAccess.Lesen => Strings.Rights_DeniedFromRead,
        ShareAccess.Aendern => Strings.Rights_DeniedFromModify,
        ShareAccess.Vollzugriff => Strings.Rights_DeniedFull,
        // Legt der Scanner nie an; die Auswertung lässt einen solchen Eintrag wirkungslos
        _ => Strings.Rights_DeniedNothing,
    };

    /// <summary>Recht eines Freigabe-Eintrags für Menschen: Erlauben wie <see cref="Label(ShareAccess)"/>, Verweigern wie <see cref="DenyLabel"/>.</summary>
    public static string Label(ShareAce ace)
    {
        ArgumentNullException.ThrowIfNull(ace);
        return ace.IsDeny ? DenyLabel(ace.Access) : Label(ace.Access);
    }

    /// <summary>
    /// Über das Netz gilt die strengere von Freigabe- und NTFS-Berechtigung. Bei „Lesen“ genügt es nicht, die Stufe zu kappen:
    /// Schreiben und Löschen gibt es auf NTFS auch ohne Lesen, und beides lässt die Freigabe nicht durch. Wer die Berechtigungen
    /// ändern darf, kann sich das Lesen dagegen selbst geben.
    /// </summary>
    /// <param name="ntfs">Die NTFS-Rechte nach Abzug von Verweigerungen.</param>
    /// <param name="share">Stufe der Freigabe.</param>
    public static AccessLevel CapByShare(FileRights ntfs, ShareAccess share)
    {
        var level = ToLevel(ntfs);
        return share switch
        {
            ShareAccess.Vollzugriff => level,
            ShareAccess.Aendern => level > AccessLevel.Aendern ? AccessLevel.Aendern : level,
            ShareAccess.Lesen => level == AccessLevel.Vollzugriff ? AccessLevel.Lesen : ToLevel(MapGeneric(ntfs) & (ReadMask | FileRights.Traverse)),
            _ => AccessLevel.Keine,
        };
    }
}
