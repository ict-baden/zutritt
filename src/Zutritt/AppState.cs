// SPDX-License-Identifier: MIT
using Zutritt.Core.Analysis;
using Zutritt.Core.Model;
using Zutritt.Core.Storage;
using Zutritt.Core;
using Zutritt.Demo;
using Zutritt.Core.Resources;

namespace Zutritt;

public enum NoticeKind { Info, Success, Warning, Error }

/// <summary>Was nach einem Scan nicht geklappt hat, als Satz mit Fehlercode; null = hat geklappt.</summary>
public sealed record AdoptProblems(string? NotSaved, string? NotCompared);

/// <summary>
/// Gemeinsamer Zustand aller Seiten: Datenbank, geladener Lauf und Vergleich. Alle Methoden werden vom
/// UI-Thread aufgerufen; Datenbankzugriffe laufen nacheinander im Hintergrund, weil eine SQLite-Verbindung
/// nicht von zwei Threads gleichzeitig benutzt werden darf.
/// </summary>
public sealed class AppState : IDisposable
{
    private readonly SemaphoreSlim _storeGate = new(1, 1);
    private readonly string? _tempDatabase;
    private Dictionary<string, RuleInfo>? _rules;

    private AppState(ScanStore? store, string databasePath, bool isDemo, bool strict, string? tempDatabase)
    {
        Store = store;
        DatabasePath = databasePath;
        IsDemo = isDemo;
        Strict = strict;
        _tempDatabase = tempDatabase;
    }

    public ScanStore? Store { get; }
    public string DatabasePath { get; }
    public bool IsDemo { get; }
    /// <summary>Das Fenster zeigt mit <c>--db</c> eine andere als die eigene Datenbank.</summary>
    public bool IsOtherDatabase { get; private init; }

    /// <summary>
    /// Screenshot-Modus: Fehler nicht als Meldung abfangen, sondern durchreichen, damit ein unvollständiges
    /// Bild nie unbemerkt entsteht.
    /// </summary>
    public bool Strict { get; }

    /// <summary>Problem beim Start (z. B. Datenbank nicht zu öffnen), wird nach dem Öffnen des Fensters gemeldet.</summary>
    public string? StartupProblem { get; private set; }

    public ScanResult? Scan { get; private set; }
    public ComparisonResult? Comparison { get; private set; }

    /// <summary>Ein anderer Lauf ist geladen (oder keiner mehr).</summary>
    public event Action? ScanChanged;
    /// <summary>Vergleich neu berechnet (anderer älterer Lauf gewählt).</summary>
    public event Action? ComparisonChanged;
    /// <summary>Gespeicherte Läufe haben sich geändert (neuer Lauf, gelöscht).</summary>
    public event Action? RunsChanged;
    public event Action<string>? FolderRequested;
    public event Action<string>? PageRequested;
    public event Action<NoticeKind, string>? Notice;

    // ================= Öffnen =================

    /// <summary>Was das Fenster nach diesem Aufruf zeigt: Demo, eine andere Datenbank (<c>--db</c>) oder die eigene.</summary>
    internal static AppState For(StartOptions options) =>
        options.Mode == AppMode.Demo ? OpenDemo(strict: false) : options.DatabasePath.Length > 0 ? OpenOther(options.DatabasePath) : Open();

    /// <summary>Normaler Start mit der Datenbank unter %LocalAppData%\Zutritt.</summary>
    public static AppState Open(string? databasePath = null) => Open(databasePath ?? "", other: false);

    private static AppState Open(string path, bool other)
    {
        try
        {
            if (path.Length == 0) path = ScanStore.DefaultPath;
            if (other) RequireFile(path);
            return new AppState(new ScanStore(path), path, isDemo: false, strict: false, tempDatabase: null) { IsOtherDatabase = other };
        }
        catch (Exception ex)
        {
            // Ohne Datenbank bleibt Zutritt benutzbar (scannen, ansehen, Bericht), speichert aber nichts.
            var reason = ErrorCodes.Describe(ex, ErrorCodes.DatabaseOpen);
            return new AppState(null, path, isDemo: false, strict: false, tempDatabase: null)
            {
                IsOtherDatabase = other,
                StartupProblem = path.Length > 0 ? Texts.Format(Strings.App_DbNotOpenPath, path, reason) : Texts.Format(Strings.App_DbNotOpen, reason),
            };
        }
    }

    /// <summary>
    /// Fenster mit einer anderen Datenbank (<c>Zutritt.exe --db …</c>), etwa der einer geplanten Aufgabe unter einem
    /// Dienstkonto. Sie muss vorhanden sein: Ein Tippfehler soll keine leere Datei anlegen, sondern gemeldet werden.
    /// </summary>
    public static AppState OpenOther(string databasePath) => Open(databasePath, other: true);

    /// <summary>
    /// Der Ordner eines anderen Kontos ist ohne Administratorrechte gesperrt – das ist etwas anderes als „nicht gefunden“, und
    /// <see cref="File.Exists"/> unterscheidet es nicht.
    /// </summary>
    private static void RequireFile(string path)
    {
        string? problem = null;
        try
        {
            if (File.GetAttributes(path).HasFlag(FileAttributes.Directory)) problem = Strings.App_FileNotFound;
        }
        catch (UnauthorizedAccessException)
        {
            problem = Strings.Store_AccessDenied;
        }
        catch (IOException)
        {
            problem = Strings.App_FileNotFound;
        }
        if (problem is not null) throw new ScanStoreException(problem, ErrorCodes.DatabaseOpen);
    }

    /// <summary>
    /// Demo: zwei eingebaute Läufe in einer temporären Datenbank, damit die echte unberührt bleibt.
    /// <paramref name="strict"/> (Screenshots) reicht Fehler durch, sonst werden sie gemeldet.
    /// </summary>
    public static AppState OpenDemo(bool strict)
    {
        var temp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"Zutritt-Demo-{Environment.ProcessId}-{Guid.NewGuid():N}.db");
        var (older, newer) = DemoData.Create();
        if (strict) return CreateDemo(temp, older, newer, strict: true);
        try
        {
            return CreateDemo(temp, older, newer, strict: false);
        }
        catch (Exception ex)
        {
            DeleteDatabaseFiles(temp);
            var state = new AppState(null, "", isDemo: true, strict: false, tempDatabase: null)
            {
                StartupProblem = Texts.Format(Strings.App_DemoDbFailed, ErrorCodes.Describe(ex)),
            };
            state.SetScan(newer, null);
            return state;
        }
    }

    /// <summary>
    /// Leere temporäre Datenbank, Fehler werden durchgereicht – für die versteckte Messung mit großen Demo-Läufen.
    /// Die Datei wird beim Beenden gelöscht.
    /// </summary>
    internal static AppState OpenTemporary()
    {
        var temp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"Zutritt-Messung-{Environment.ProcessId}-{Guid.NewGuid():N}.db");
        return new AppState(new ScanStore(temp), temp, isDemo: true, strict: true, temp);
    }

    private static AppState CreateDemo(string temp, ScanResult older, ScanResult newer, bool strict)
    {
        var store = new ScanStore(temp);
        var state = new AppState(store, temp, isDemo: true, strict, temp);
        try
        {
            store.Save(older);
            store.Save(newer);
        }
        catch
        {
            state.Dispose();
            throw;
        }

        ComparisonResult? comparison = null;
        if (strict) comparison = ScanComparer.Compare(older, newer);
        else
        {
            try { comparison = ScanComparer.Compare(older, newer); }
            catch (Exception ex) { state.StartupProblem = Texts.Format(Strings.App_DemoCompareFailed, ErrorCodes.Describe(ex, ErrorCodes.ComparisonFailed)); }
        }
        state.SetScan(newer, comparison);
        return state;
    }

    // ================= Läufe =================

    public void SetScan(ScanResult? scan, ComparisonResult? comparison)
    {
        Scan = scan;
        Comparison = comparison;
        ScanChanged?.Invoke();
    }

    /// <summary>Datenbankarbeit im Hintergrund, nacheinander.</summary>
    public async Task<T> WithStoreAsync<T>(Func<ScanStore, T> work)
    {
        var store = Store ?? throw new ScanStoreException(Strings.App_NoDatabase, ErrorCodes.DatabaseOpen);
        await _storeGate.WaitAsync();
        try { return await Task.Run(() => work(store)); }
        finally { _storeGate.Release(); }
    }

    public Task<IReadOnlyList<ScanSummary>> ListRunsAsync() =>
        Store is null ? Task.FromResult<IReadOnlyList<ScanSummary>>([]) : WithStoreAsync(s => s.List());

    /// <summary>
    /// Gespeicherten Lauf laden und mit seinem Vorgänger (gleiche Ziele) vergleichen. Scheitert der Vergleich (etwa an einem
    /// beschädigten älteren Lauf), wird der Lauf trotzdem geladen; das Ergebnis nennt dann den Grund mit Code, sonst null.
    /// </summary>
    public async Task<string?> OpenRunAsync(long id)
    {
        var (scan, (comparison, notCompared)) = await WithStoreAsync(store =>
        {
            var scan = store.Load(id) ?? throw RunGone(id);
            return (scan, TryCompare(store, scan));
        });
        SetScan(scan, comparison);
        return notCompared;
    }

    private static ScanStoreException RunGone(long id) => new(Texts.Format(Strings.App_RunGone, id), ErrorCodes.DatabaseRead);

    /// <summary>Ziele und Optionen eines gespeicherten Laufs, für einen neuen Scan mit denselben.</summary>
    public Task<ScanRequest> RequestOfAsync(long id) => WithStoreAsync(store => store.LoadRequest(id) ?? throw RunGone(id));

    /// <summary>
    /// Ziele und Optionen des neuesten Laufs, um beim Start das leere Formular auszufüllen. null, wenn es nichts gibt oder schon ein
    /// Lauf geladen ist, und in der Demo: Deren Server gibt es nicht. Eine Zugabe – sind sie nicht lesbar, bleibt das Formular leer.
    /// </summary>
    public async Task<ScanRequest?> LastRequestAsync()
    {
        if (Store is null || IsDemo || Scan is not null) return null;
        try
        {
            return await WithStoreAsync(store => store.List() is [var newest, ..] ? store.LoadRequest(newest.Id) : null);
        }
        catch (ScanStoreException ex)
        {
            Zutritt.Core.Diagnostics.Log.Error("Einstellungen des letzten Laufs nicht gelesen", ex, withStack: false);
            return null;
        }
    }

    /// <summary>
    /// Frisch gescannten Lauf speichern, mit dem Vorgänger vergleichen und laden. Scheitert das Speichern – oder ist gar
    /// keine Datenbank offen – oder der Vergleich, wird der Lauf trotzdem geladen (ansehen, Bericht erstellen); das Ergebnis
    /// nennt dann die Gründe.
    /// </summary>
    public async Task<AdoptProblems> AdoptAsync(ScanResult scan)
    {
        ComparisonResult? comparison = null;
        string? notSaved = null, notCompared = null;
        if (Store is null)
        {
            // Die Datenbank ließ sich beim Start nicht öffnen: Der Lauf ist nirgends gespeichert – das muss die Meldung
            // nach dem Scan sagen, nicht nur der Hinweis beim Start
            notSaved = ErrorCodes.WithCode(Strings.App_NoDatabase, ErrorCodes.DatabaseOpen);
        }
        else
        {
            try
            {
                await WithStoreAsync(store => store.Save(scan));
                RunsChanged?.Invoke();
            }
            catch (Exception ex) when (!Strict && ex is ScanStoreException or IOException)
            {
                Zutritt.Core.Diagnostics.Log.Error("Lauf nicht gespeichert", ex, withStack: false);
                notSaved = ErrorCodes.Describe(ex, ErrorCodes.DatabaseSave);
            }
            (comparison, notCompared) = await WithStoreAsync(store => TryCompare(store, scan));
        }
        SetScan(scan, comparison);
        return new AdoptProblems(notSaved, notCompared);
    }

    /// <summary>Den geladenen Lauf mit einem frei gewählten älteren Lauf vergleichen.</summary>
    public async Task CompareWithAsync(long olderId)
    {
        if (Scan is not { } scan) return;
        var comparison = await WithStoreAsync(store => store.Load(olderId) is { } older ? ScanComparer.Compare(older, scan) : null);
        if (!ReferenceEquals(scan, Scan)) return; // inzwischen anderer Lauf geladen
        Comparison = comparison;
        ComparisonChanged?.Invoke();
    }

    public async Task DeleteRunAsync(long id)
    {
        await WithStoreAsync(store => { store.Delete(id); return true; });
        if (Scan is { } scan && scan.Id == id) SetScan(null, null);
        else if (Comparison is { } c && c.Older.Id == id)
        {
            Comparison = null;
            ComparisonChanged?.Invoke();
        }
        RunsChanged?.Invoke();
    }

    /// <summary>Vergleich mit dem Vorgänger; scheitert er, bleibt der Lauf ohne ihn vollständig nutzbar.</summary>
    private (ComparisonResult? Comparison, string? Problem) TryCompare(ScanStore store, ScanResult scan)
    {
        try
        {
            return (CompareWithPrevious(store, scan), null);
        }
        catch (Exception ex) when (!Strict)
        {
            Zutritt.Core.Diagnostics.Log.Error("Vergleich mit dem Vorgänger fehlgeschlagen", ex, withStack: ex is not (ScanStoreException or IOException));
            return (null, ErrorCodes.WithCode(ex.Message, ErrorCodes.ComparisonFailed));
        }
    }

    private static ComparisonResult? CompareWithPrevious(ScanStore store, ScanResult scan)
    {
        var previous = store.FindPrevious(scan);
        if (previous is null) return null;
        var older = store.Load(previous.Id);
        return older is null ? null : ScanComparer.Compare(older, scan);
    }

    // ================= Namen und Regeln =================

    /// <summary>Lesbarer Name zu einer SID im geladenen Lauf (DOMÄNE\name), sonst die SID selbst.</summary>
    public string NameOf(string? sid) => NameIn(Scan, sid);

    public static string NameIn(ScanResult? scan, string? sid)
    {
        if (string.IsNullOrEmpty(sid)) return "";
        return scan is not null && scan.Principals.TryGetValue(sid, out var p) ? p.Label : sid;
    }

    /// <summary>
    /// Kurzer Name für enge Spalten: Anzeigename („QC-Leitung“, „QC-Team“), sonst der Kontoname ohne Domäne.
    /// Verwaiste und unbekannte SIDs bleiben SIDs – dort gibt es nichts Kürzeres, das stimmt.
    /// </summary>
    public string ShortNameOf(string? sid) => ShortNameIn(Scan, sid);

    public static string ShortNameIn(ScanResult? scan, string? sid)
    {
        if (string.IsNullOrEmpty(sid)) return "";
        if (scan is null || !scan.Principals.TryGetValue(sid, out var p) || p.Kind == PrincipalKind.Verwaist) return sid;
        return p.DisplayName.Length > 0 ? p.DisplayName : Labels.WithoutDomain(p.Label);
    }

    public Principal? PrincipalOf(string? sid) =>
        sid is not null && Scan is not null && Scan.Principals.TryGetValue(sid, out var p) ? p : null;

    /// <summary>Beschreibung einer Prüfregel (Titel, Erklärung, Empfehlung) aus <see cref="FindingRules.All"/>.</summary>
    public RuleInfo? Rule(string ruleId)
    {
        _rules ??= FindingRules.All.ToDictionary(r => r.Id, StringComparer.OrdinalIgnoreCase);
        return _rules.GetValueOrDefault(ruleId);
    }

    public IReadOnlyCollection<RuleInfo> Rules
    {
        get
        {
            _rules ??= FindingRules.All.ToDictionary(r => r.Id, StringComparer.OrdinalIgnoreCase);
            return _rules.Values;
        }
    }

    // ================= Zwischen Seiten =================

    public void ShowFolder(string path) => FolderRequested?.Invoke(path);
    public void ShowPage(string slug) => PageRequested?.Invoke(slug);
    public void Report(NoticeKind kind, string text) => Notice?.Invoke(kind, text);

    public void Dispose()
    {
        Store?.Dispose();
        _storeGate.Dispose();
        if (_tempDatabase is not null) DeleteDatabaseFiles(_tempDatabase);
    }

    private static void DeleteDatabaseFiles(string path)
    {
        foreach (var f in new[] { path, path + "-wal", path + "-shm" })
        {
            try { if (File.Exists(f)) File.Delete(f); } catch { /* Temp-Ordner räumt Windows irgendwann selbst auf */ }
        }
    }
}
