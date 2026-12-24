// SPDX-License-Identifier: MIT
using System.DirectoryServices.ActiveDirectory;
using System.Runtime.InteropServices;
using Zutritt.Core.Diagnostics;
using Ad = System.DirectoryServices.AccountManagement;

namespace Zutritt.Platform.Windows.Identity;

/// <summary>
/// Entscheidet, ob ein Fehler das ganze Active Directory betrifft, und liest Gruppenmitglieder auf dem Weg, der geht.
/// Von <see cref="ActiveDirectoryDirectory"/> getrennt, damit es sich ohne Domäne prüfen lässt.
/// </summary>
internal sealed class DirectoryHealth
{
    // Mehrere Fehler in Folge deuten auf eine gestörte Verbindung, auch wenn AccountManagement sie nicht als solche meldet.
    private const int FailuresUntilOffline = 3;

    // ERROR_DS_SERVER_DOWN – so melden es DirectoryEntry und DirectorySearcher
    private const int ServerDownHResult = unchecked((int)0x8007203A);

    private int _consecutiveFailures;
    private bool _directFirst;

    /// <summary>Das Verzeichnis hat geantwortet.</summary>
    public void Succeeded() => _consecutiveFailures = 0;

    /// <summary>Fehler verbuchen.</summary>
    /// <returns>true, wenn das AD jetzt als nicht erreichbar gilt (Verbindung verloren oder mehrere Fehler in Folge).</returns>
    public bool Failed(Exception ex)
    {
        _consecutiveFailures++;
        bool offline = ex is Ad.PrincipalServerDownException or ActiveDirectoryServerDownException or COMException { HResult: ServerDownHResult }
            || _consecutiveFailures >= FailuresUntilOffline;
        if (offline) _consecutiveFailures = 0;
        return offline;
    }

    /// <summary>
    /// Mitglieder einer Gruppe. <paramref name="viaAccounts"/> (AccountManagement) fragt für Mitglieder aus vertrauten Domänen deren
    /// Domänencontroller und wirft schon bei einem einzigen gelöschten oder nicht erreichbaren die ganze Liste weg; dann liest
    /// <paramref name="direct"/> das Attribut bei der eigenen Domäne. Danach kommt der Weg zuerst, der zuletzt ging – sonst
    /// wartete jede weitere Gruppe wieder auf die stumme Domäne.
    /// </summary>
    /// <remarks>
    /// Gezählt wird nur, was die eigene Domäne betrifft: Geht einer der Wege, ist sie erreichbar. Scheitern beide, kommt die
    /// Ausnahme des zweiten beim Aufrufer an, der sie mit <see cref="Failed"/> verbucht.
    /// </remarks>
    public IReadOnlyList<string> ReadMembers(Func<IReadOnlyList<string>> viaAccounts, Func<IReadOnlyList<string>> direct)
    {
        IReadOnlyList<string> members;
        try
        {
            members = _directFirst ? direct() : viaAccounts();
        }
        catch (Exception ex) when (IsDirectoryError(ex))
        {
            members = _directFirst ? viaAccounts() : direct();
            _directFirst = !_directFirst;
            // Nur die Art des Fehlers – die Meldung kann Konten und Domänen nennen
            Log.Warning($"Gruppenmitglieder ab jetzt {(_directFirst ? "direkt aus der eigenen Domäne" : "über AccountManagement")} gelesen ({ex.GetType().Name})");
        }
        Succeeded();
        return members;
    }

    /// <summary>Erwartbare Verzeichnisfehler (kein DC, keine Rechte, Netzwerk) – keine Programmierfehler.</summary>
    public static bool IsDirectoryError(Exception ex) => ex is Ad.PrincipalException
        or ExternalException // COMException, DirectoryServicesCOMException
        or ActiveDirectoryObjectNotFoundException
        or ActiveDirectoryOperationException
        or ActiveDirectoryServerDownException
        or System.DirectoryServices.Protocols.DirectoryException
        or InvalidOperationException
        or UnauthorizedAccessException
        or ArgumentException;
}
