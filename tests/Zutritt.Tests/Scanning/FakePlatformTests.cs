// SPDX-License-Identifier: MIT
using Zutritt.Core.Analysis;
using Zutritt.Core.Identity;
using Zutritt.Tests.Analysis;
using Zutritt.Core.Model;
using Zutritt.Core.Platform;
using Zutritt.Core.Scanning;

namespace Zutritt.Tests.Scanning;

/// <summary>
/// Der Scanner über die Plattform-Schnittstelle – mit einer Attrappe statt Windows, deshalb auf jedem System.
/// Die echten Ordner, Freigaben und Konten prüfen die Tests unter Windows/Scanning.
/// </summary>
public sealed class FakePlatformTests
{
    private const string User = "S-1-5-21-1111111111-2222222222-3333333333-1001";

    [Fact]
    public async Task Ohne_Plattform_kein_Scan_mit_deutscher_Meldung()
    {
        var scanner = new Scanner(platform: null);
        Assert.False(scanner.IsSupported);
        var ex = await Assert.ThrowsAsync<PlatformNotSupportedException>(() => scanner.RunAsync(new ScanRequest { Targets = [@"C:\Daten"] }));
        Assert.Contains("nur unter Windows", ex.Message);
    }

    [Fact]
    public async Task Baum_wird_ueber_die_Plattform_abgelaufen()
    {
        var platform = new FakeScanPlatform()
            .Folder(@"D:\Daten", explicitAce: true)
            .Folder(@"D:\Daten\Labor")
            .Folder(@"D:\Daten\Labor\QC", explicitAce: true)
            .Folder(@"D:\Daten\Kaputt", listError: "Zugriff verweigert");
        var scanner = new Scanner(platform, (_, _) => { }, _ => []);

        var scan = await scanner.RunAsync(new ScanRequest { Targets = [@"D:\Daten"] });

        Assert.Equal(@"TEST\scanner", scan.ScannedBy);
        Assert.Equal(4, scan.FoldersVisited);
        // Gespeichert: Wurzel, eigene Einträge, Fehler – nicht der reine Erbe „Labor“
        Assert.Equal([@"D:\Daten", @"D:\Daten\Kaputt", @"D:\Daten\Labor\QC"], scan.Folders.Select(f => f.Path).Order(StringComparer.Ordinal));
        var broken = Assert.Single(scan.Errors);
        Assert.Equal(@"D:\Daten\Kaputt", broken.Path);
        Assert.Equal("Inhalt nicht auflistbar: Zugriff verweigert", broken.Message);
    }

    [Fact]
    public async Task Nicht_erreichbares_Ziel_ist_ein_Fehler_kein_Abbruch()
    {
        var platform = new FakeScanPlatform();
        var scan = await new Scanner(platform, (_, _) => { }, _ => []).RunAsync(new ScanRequest { Targets = [@"\\FS01\Weg"] });

        var node = Assert.Single(scan.Folders);
        Assert.Equal("Ziel nicht erreichbar: Netzwerkpfad nicht gefunden", node.Error);
        Assert.Contains(scan.Errors, e => e.Path == @"\\FS01\Weg");
        Assert.Equal(0, scan.FoldersVisited); // bisher „1 Ordner geprüft“
    }

    [Fact]
    public async Task Server_ohne_Freigabeliste_wird_als_nicht_geprueft_gezaehlt()
    {
        var platform = new FakeScanPlatform().Folder(@"D:\Daten");
        var scan = await new Scanner(platform, (_, _) => { }, _ => []).RunAsync(new ScanRequest { Targets = [@"D:\Daten", @"\\FS02"] });

        Assert.Equal([@"\\FS02"], scan.TargetsWithoutRoot);
        Assert.Equal((1, 2), Core.Analysis.ScanCoverage.Count(scan));
    }

    [Fact]
    public async Task Konten_kommen_vom_Resolver_der_Plattform()
    {
        var platform = new FakeScanPlatform().Folder(@"D:\Daten", explicitAce: true);
        platform.Directory.Add(User, @"TEST\max", PrincipalKind.Benutzer);

        var scan = await new Scanner(platform).RunAsync(new ScanRequest { Targets = [@"D:\Daten"] });

        Assert.Equal(@"TEST\max", scan.Principals[User].Name);
        Assert.Equal(1, platform.ResolversCreated);
    }

    [Fact]
    public async Task Server_ohne_Antwort_haelt_den_Lauf_nicht_an()
    {
        using var never = new ManualResetEventSlim(false);
        var platform = new FakeScanPlatform { HangOnShares = never };
        var scanner = new Scanner(platform, (_, _) => { }, _ => []) { ShareTimeout = TimeSpan.FromMilliseconds(300) };
        try
        {
            var scan = await scanner.RunAsync(new ScanRequest { Targets = [WindowsPath.Server("FS01")] });
            var error = Assert.Single(scan.Errors);
            Assert.Contains("keine Antwort innerhalb von 300 Millisekunden", error.Message);
        }
        finally
        {
            never.Set();
        }
    }

    // ---------- DFS ----------

    private static readonly ShareAce EveryoneRead = new("S-1-1-0", ShareAccess.Lesen, false);
    private static readonly ShareAce EveryoneFull = new("S-1-1-0", ShareAccess.Vollzugriff, false);

    /// <summary>Namensraum \\FIRMA\dfs (liegt auf \\DC01\dfs, Jeder: Lesen) mit Verknüpfung „Labor“ → \\FS01\Labor (Jeder: Vollzugriff).</summary>
    private static FakeScanPlatform DfsPlatform() => new FakeScanPlatform()
        .Share("DC01", "dfs", EveryoneRead)
        .Share("FIRMA", "dfs", EveryoneRead)
        .Share("FS01", "Labor", EveryoneFull)
        .Dfs(@"\\FIRMA\dfs", "DC01", "dfs")
        .Dfs(@"\\FIRMA\dfs\Abteilungen\Labor", "FS01", "Labor")
        .Folder(@"\\FIRMA\dfs", explicitAce: true)
        .Folder(@"\\FIRMA\dfs\Abteilungen")
        .Folder(@"\\FIRMA\dfs\Abteilungen\Labor", explicitAce: true)
        .Folder(@"\\FIRMA\dfs\Abteilungen\Labor\QC", explicitAce: true)
        .Folder(@"\\FIRMA\dfs\Allgemein", explicitAce: true);

    [Fact]
    public async Task DFS_Wurzel_Ordner_hinter_einer_Verknuepfung_bekommen_die_Zielfreigabe()
    {
        // Praxistest 2026-11-20: Der Bericht zeigte für Ordner hinter einer Verknüpfung die Freigabe-Rechte der
        // DFS-Wurzel („Lesen“), der Benutzer konnte über den DFS-Pfad aber schreiben.
        var scan = await new Scanner(DfsPlatform(), (_, _) => { }, _ => []).RunAsync(new ScanRequest { Targets = [@"\\FIRMA\dfs"] });

        string? ShareOf(string path) => scan.Folders.Single(f => f.Path == path).ShareUnc;
        Assert.Equal(@"\\DC01\dfs", ShareOf(@"\\FIRMA\dfs"));
        Assert.Equal(@"\\DC01\dfs", ShareOf(@"\\FIRMA\dfs\Allgemein"));
        Assert.Equal(@"\\FS01\Labor", ShareOf(@"\\FIRMA\dfs\Abteilungen\Labor"));
        Assert.Equal(@"\\FS01\Labor", ShareOf(@"\\FIRMA\dfs\Abteilungen\Labor\QC"));
        // Die Freigabe des Namensraums unter dem Namen der Domäne zählt nicht eigens: Es ist dieselbe wie \\DC01\dfs
        Assert.Equal([@"\\DC01\dfs", @"\\FS01\Labor"], scan.Shares.Select(s => s.UncPath).Order(StringComparer.Ordinal));

        var person = EffectiveAccessInternals.Grant(scan, scan.Folders.Single(f => f.Path == @"\\FIRMA\dfs\Abteilungen\Labor\QC"), User);
        Assert.Equal(AccessLevel.Aendern, person.Effective);
        var inRoot = EffectiveAccessInternals.Grant(scan, scan.Folders.Single(f => f.Path == @"\\FIRMA\dfs\Allgemein"), User);
        Assert.Equal(AccessLevel.Lesen, inRoot.Effective);
    }

    [Theory]
    [InlineData(@"\\FIRMA\dfs\Abteilungen\Labor")]
    [InlineData(@"\\FIRMA\dfs\Abteilungen\Labor\QC")]
    public async Task DFS_Ziel_auf_oder_unter_einer_Verknuepfung_bekommt_die_Zielfreigabe(string target)
    {
        var scan = await new Scanner(DfsPlatform(), (_, _) => { }, _ => []).RunAsync(new ScanRequest { Targets = [target] });

        Assert.All(scan.Folders, f => Assert.Equal(@"\\FS01\Labor", f.ShareUnc));
        Assert.Equal(@"\\FS01\Labor", Assert.Single(scan.Shares).UncPath);
    }

    [Fact]
    public async Task DFS_Zielfreigabe_nicht_lesbar_zaehlt_als_Rechte_nicht_lesbar()
    {
        var platform = new FakeScanPlatform()
            .Share("FIRMA", "dfs", EveryoneRead).Share("DC01", "dfs", EveryoneRead)
            .Dfs(@"\\FIRMA\dfs", "DC01", "dfs").Dfs(@"\\FIRMA\dfs\Fern", "NAS9", "Daten")
            .Folder(@"\\FIRMA\dfs", explicitAce: true).Folder(@"\\FIRMA\dfs\Fern", explicitAce: true);
        var scan = await new Scanner(platform, (_, _) => { }, _ => []).RunAsync(new ScanRequest { Targets = [@"\\FIRMA\dfs"] });

        Assert.Equal(@"\\NAS9\Daten", scan.Folders.Single(f => f.Path == @"\\FIRMA\dfs\Fern").ShareUnc);
        var share = scan.Shares.Single(s => s.UncPath == @"\\NAS9\Daten");
        Assert.False(share.PermissionsReadable);
        // Ohne lesbare Freigabe-Rechte zählt NTFS allein – nie die Rechte der DFS-Wurzel
        var person = EffectiveAccessInternals.Grant(scan, scan.Folders.Single(f => f.Path == @"\\FIRMA\dfs\Fern"), User);
        Assert.Equal(AccessLevel.Aendern, person.Effective);
    }

    [Fact]
    public async Task Gewoehnliche_Freigabe_fragt_DFS_nur_einmal_und_bleibt_wie_sie_ist()
    {
        var platform = new FakeScanPlatform().Share("FS01", "Labor", EveryoneFull)
            .Folder(@"\\FS01\Labor", explicitAce: true).Folder(@"\\FS01\Labor\A").Folder(@"\\FS01\Labor\A\B");
        var scan = await new Scanner(platform, (_, _) => { }, _ => []).RunAsync(new ScanRequest { Targets = [@"\\FS01\Labor\A"] });

        Assert.All(scan.Folders, f => Assert.Equal(@"\\FS01\Labor", f.ShareUnc));
        Assert.Equal([@"\\FS01\Labor"], platform.DfsQueries);
    }

    [Fact]
    public async Task Nicht_verfolgte_Verweise_stehen_einzeln_da_der_Rest_als_Zahl()
    {
        var platform = new FakeScanPlatform().Folder(@"D:\Daten").Folder(@"D:\Andere").Folder(@"D:\Andere\Link", link: true);
        for (int i = 1; i <= 13; i++) platform.Folder($@"D:\Daten\L{i:00}", link: true).Folder($@"D:\Daten\L{i:00}\Dahinter", explicitAce: true);
        platform.Folder(@"D:\Daten\L99", explicitAce: true, link: true); // eigene Rechte: steht als Ordner im Ergebnis

        var scan = await new Scanner(platform, (_, _) => { }, FindingRules.Evaluate).RunAsync(new ScanRequest { Targets = [@"D:\Daten", @"D:\Andere"] });

        Assert.Equal([.. Enumerable.Range(1, 11).Select(i => $@"D:\Daten\L{i:00}"), @"D:\Daten\L99", @"D:\Andere\Link"],
            scan.Errors.Select(e => e.Path).OrderBy(p => p.StartsWith(@"D:\Andere", StringComparison.Ordinal)).ThenBy(p => p, StringComparer.Ordinal));
        Assert.Equal(@"3 weitere Verweise (Junction, symbolischer Link oder eingehängtes Volume) unter „D:\Daten“, nicht verfolgt",
            scan.Errors.Single(e => e.Path == @"D:\Daten\L11").Message);
        Assert.DoesNotContain(scan.Folders, f => f.Path.EndsWith("Dahinter", StringComparison.Ordinal));
        var zt09 = scan.Findings.Where(f => f.RuleId == "ZT09").ToList();
        Assert.Equal(13, zt09.Count);
        Assert.StartsWith("Nicht geprüft: Junction, symbolischer Link oder eingehängtes Volume, nicht verfolgt", zt09.Single(f => f.Path.EndsWith("L01", StringComparison.Ordinal)).Message);
        Assert.StartsWith("Ordner nur teilweise geprüft: Junction, ", zt09.Single(f => f.Path.EndsWith("L99", StringComparison.Ordinal)).Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // Verweis mit eigenen Rechten
    public async Task Hinter_einem_neuen_Verweis_ist_nichts_behoben(bool ownRights)
    {
        static Task<ScanResult> Run(FakeScanPlatform p) => new Scanner(p, (_, _) => { }, FindingRules.Evaluate).RunAsync(new ScanRequest { Targets = [@"D:\Daten"] });
        // „Archiv“ ist auf ein eigenes Volume umgezogen und jetzt eingehängt; „Alt“ ist wirklich ohne eigene Rechte
        var older = await Run(new FakeScanPlatform().Folder(@"D:\Daten").Folder(@"D:\Daten\Archiv").Folder(@"D:\Daten\Archiv\A", explicitAce: true)
            .Folder(@"D:\Daten\Alt", explicitAce: true));
        var newer = await Run(new FakeScanPlatform().Folder(@"D:\Daten").Folder(@"D:\Daten\Archiv", explicitAce: ownRights, link: true).Folder(@"D:\Daten\Alt"));

        var c = ScanComparer.Compare(older, newer);
        Assert.Equal([@"D:\Daten\Archiv\A"], c.UncheckedFolders);
        Assert.Equal([@"D:\Daten\Alt"], c.FoldersRemoved);
    }

    [Theory]
    [InlineData("de")]
    [InlineData("zh-Hans")] // der ältere Lauf entstand in einer anderen Sprache, seine Texte bleiben darin
    public async Task Entfernter_eigener_Eintrag_an_einem_Verweis_ist_behoben(string olderLanguage)
    {
        static Task<ScanResult> Run(bool ownRights, bool link = true, int others = 0)
        {
            var p = new FakeScanPlatform().Folder(@"D:\Daten").Folder(@"D:\Daten\L", explicitAce: ownRights, link: link);
            for (int i = 0; i < others; i++) p.Folder($@"D:\Daten\A{i:00}", link: true);
            // Statt der Regeln genügt ein Befund je Ordner mit eigenem Eintrag
            return new Scanner(p, (_, _) => { }, s => [.. s.Folders.Where(f => f.HasExplicitAces && f.Depth > 0).Select(f =>
                new Finding { RuleId = "ZT01", Severity = Severity.Hoch, Path = f.Path, Sid = User, Message = "Darf ändern" })]).RunAsync(new ScanRequest { Targets = [@"D:\Daten"] });
        }
        ScanResult older;
        using (TestCulture.Use(olderLanguage)) older = await Run(ownRights: true);
        // Zwölf weitere Verweise davor: L steht dann nur noch in der Sammelmeldung oder gar nicht mehr in der Fehlerliste
        foreach (var newer in new[] { await Run(ownRights: false), await Run(ownRights: false, others: 10), await Run(ownRights: false, others: 12) })
        {
            Assert.DoesNotContain(newer.Folders, f => f.Path == @"D:\Daten\L");
            var c = ScanComparer.Compare(older, newer);
            Assert.Equal([@"D:\Daten\L"], c.ResolvedFindings.Select(f => f.Path));
            Assert.Equal([@"D:\Daten\L"], c.FoldersRemoved);
            Assert.Empty(c.UncheckedFindings);
            Assert.Empty(c.UncheckedFolders);

            // Umgekehrt: neu, und der ältere Lauf hatte dort nachgesehen
            var back = ScanComparer.Compare(newer, older);
            Assert.Equal([@"D:\Daten\L"], back.NewFindings.Select(f => f.Path));
            Assert.Equal(0, back.NewFindingsNotCheckedBefore);
        }

        // War L vorher ein gewöhnlicher Ordner, liegt der jetzt womöglich hinter dem Verweis
        var replaced = ScanComparer.Compare(await Run(ownRights: true, link: false), await Run(ownRights: false));
        Assert.Empty(replaced.ResolvedFindings);
        Assert.Equal([@"D:\Daten\L"], replaced.UncheckedFolders);
    }

    [Fact]
    public async Task Nicht_auflistbarer_Ordner_ohne_eigene_Rechte_ist_keine_Rechteaenderung()
    {
        static Task<ScanResult> Run(string? error, int? depth = null) =>
            new Scanner(new FakeScanPlatform().Folder(@"D:\Daten", explicitAce: true).Folder(@"D:\Daten\A", listError: error), (_, _) => { }, FindingRules.Evaluate)
                .RunAsync(new ScanRequest { Targets = [@"D:\Daten"], MaxDepth = depth });
        var readable = await Run(null);
        var locked = await Run("Zugriff verweigert");
        Assert.Contains(locked.Folders, f => f is { Path: @"D:\Daten\A", PermissionsRead: true });
        Assert.Equal((1, 1), (readable.FoldersWithOwnRights, locked.FoldersWithOwnRights));

        // Der flache Lauf listet A gar nicht erst auf – am Server ist nichts anders
        foreach (var (older, newer) in new[] { (readable, locked), (locked, readable), (locked, await Run("Zugriff verweigert", depth: 1)) })
        {
            var c = ScanComparer.Compare(older, newer);
            Assert.Equal(0, c.AclAndFolderChanges);
            Assert.Empty(c.AccessChanges);
        }
    }

    /// <summary>Plattform im Speicher: Ordner mit Rechten und Fehlern, auf Wunsch Freigaben und DFS-Ziele.</summary>
    private sealed class FakeScanPlatform : IScanPlatform
    {
        private readonly Dictionary<string, (bool ExplicitAce, string? ListError, bool Link)> _folders = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ShareInfo> _shares = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DfsTarget> _dfs = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Welche Pfade nach DFS gefragt wurden, in dieser Reihenfolge.</summary>
        public List<string> DfsQueries { get; } = [];

        public FakeScanPlatform Share(string server, string name, params ShareAce[] permissions)
        {
            var share = new ShareInfo { Server = server, Name = name, Permissions = [.. permissions] };
            _shares[share.UncPath] = share;
            return this;
        }

        public FakeScanPlatform Dfs(string entryPath, string server, string share)
        {
            _dfs[entryPath] = new DfsTarget(server, share);
            return this;
        }

        public DfsTarget? ResolveDfs(string uncPath)
        {
            DfsQueries.Add(uncPath);
            return _dfs.GetValueOrDefault(uncPath);
        }

        public FakeDirectory Directory { get; } = new();
        public ManualResetEventSlim? HangOnShares { get; init; }
        public int ResolversCreated { get; private set; }

        public FakeScanPlatform Folder(string path, bool explicitAce = false, string? listError = null, bool link = false)
        {
            _folders[path] = (explicitAce, listError, link);
            return this;
        }

        public string CurrentUserName => @"TEST\scanner";

        public IdentityResolver CreateIdentityResolver()
        {
            ResolversCreated++;
            return new IdentityResolver([Directory]);
        }

        public ScanTarget? ParseTarget(string? raw, out string? error)
        {
            error = null;
            var t = WindowsPath.TrimEnd(raw!.Trim());
            if (!WindowsPath.IsUnc(t)) return new ScanTarget(TargetKind.LocalPath, t);
            var parts = WindowsPath.Segments(t);
            return parts.Length == 1 ? new ScanTarget(TargetKind.Server, t, parts[0]) : new ScanTarget(TargetKind.UncPath, t, parts[0], parts[1]);
        }

        public string? FullLocalPath(string path) => path;

        public ShareListing EnumerateShares(string server)
        {
            HangOnShares?.Wait();
            return new([], "Kein Serverdienst", ServerServiceStopped: true);
        }

        public ShareLookup LookupShare(string server, string share)
            => _shares.TryGetValue(WindowsPath.Unc(server, share), out var info)
                ? new(new ShareRead(info, null), null, NotFound: false)
                : new(null, "Netzwerkpfad nicht gefunden", NotFound: false);

        public TargetProbe Probe(string path)
            => _folders.ContainsKey(path) ? TargetProbe.Directory : TargetProbe.Unreachable("Netzwerkpfad nicht gefunden");

        public FolderNode ReadSecurity(string path, int depth, bool isFile, bool followLinks, byte[]? parentDescriptor, bool readParent,
            bool wantDescriptor, out byte[]? descriptor)
        {
            descriptor = null;
            var node = new FolderNode { Path = path, Depth = depth, IsFile = isFile, OwnerSid = "S-1-5-32-544" };
            var inherited = new AceEntry
            {
                Sid = "S-1-5-32-544", Rights = FileRights.FullControl, IsInherited = depth > 0,
                Inheritance = AceInheritance.ContainerInherit | AceInheritance.ObjectInherit,
            };
            node.Aces.Add(inherited);
            // Eigener Eintrag hier; vererbt kommt er bei allen Unterordnern an
            var modify = new AceEntry { Sid = User, Rights = FileRights.Modify, Inheritance = AceInheritance.ContainerInherit | AceInheritance.ObjectInherit };
            for (var above = WindowsPath.Parent(path); above is not null; above = WindowsPath.Parent(above))
            {
                if (_folders.TryGetValue(above, out var a) && a.ExplicitAce)
                {
                    node.Aces.Add(modify with { IsInherited = true });
                    break;
                }
            }
            if (_folders.TryGetValue(path, out var f) && f.ExplicitAce) node.Aces.Add(modify);
            return node;
        }

        public string? ListDirectory(string directory, List<DirEntry> entries)
        {
            foreach (var (path, folder) in _folders)
                if (WindowsPath.Parent(path) is { } parent && parent.Equals(directory, StringComparison.OrdinalIgnoreCase))
                    entries.Add(new DirEntry(WindowsPath.LastSegment(path), IsDirectory: true, folder.Link));
            return _folders.TryGetValue(directory, out var f) ? f.ListError : null;
        }
    }
}
