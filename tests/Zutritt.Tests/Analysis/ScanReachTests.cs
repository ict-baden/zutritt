// SPDX-License-Identifier: MIT
using Zutritt.Core.Analysis;
using Zutritt.Core.Model;
using Zutritt.Core.Reports;
using static Zutritt.Tests.Analysis.ScanBuilder;
using S = Zutritt.Tests.TestSupport.SampleScan;

namespace Zutritt.Tests.Analysis;

/// <summary>
/// „Behoben“ und „entfallen“ nur, wo der neuere Lauf wirklich nachgesehen hat. Bisher galt alles als behoben, was im neueren
/// Lauf fehlte – auch wenn der Server aus, der Ordner gesperrt oder das Konto nicht mehr zuzuordnen war.
/// </summary>
public sealed class ScanReachTests
{
    private static readonly ShareAce EveryoneFull = new(S.Everyone, ShareAccess.Vollzugriff, false);
    private static readonly string Max = Sid(1107);

    private static ScanResult Evaluated(ScanBuilder b)
    {
        b.Scan.Findings.AddRange(FindingRules.Evaluate(b.Scan));
        return b.Scan;
    }

    private static ComparisonResult Compare(ScanBuilder older, ScanBuilder newer) => ScanComparer.Compare(Evaluated(older), Evaluated(newer));

    private static IEnumerable<string> Rules(IEnumerable<Finding> findings) => findings.Select(f => f.RuleId).Order(StringComparer.Ordinal);

    /// <summary>\\SRV\Daten mit „Jeder: Ändern“, darunter \QC und \QC\Tief mit Rechten für max – ergibt ZT01, ZT03 (zweimal), ZT05, ZT08.</summary>
    private static ScanBuilder Full()
    {
        var b = new ScanBuilder().User(Max, @"T\max").WithShare(EveryoneFull);
        b.Folder("", 0, Allow(S.Everyone, S.Modify));
        b.Folder(@"\QC", 1, Allow(Max, S.Full), Allow(S.Everyone, S.Modify, inherited: true));
        b.Folder(@"\QC\Tief", 2, Allow(Max, S.Modify), Allow(S.Everyone, S.Modify, inherited: true));
        return b;
    }

    private static void AssertNothingGone(ComparisonResult c)
    {
        Assert.Empty(c.ResolvedFindings);
        Assert.Empty(c.FoldersRemoved);
    }

    // ---------- Ziele und Ordner ----------

    [Fact]
    public void Wurzel_nicht_erreichbar_ergibt_nichts_Behobenes()
    {
        var newer = new ScanBuilder();
        newer.Scan.Folders.Add(new FolderNode { Path = Share, Error = "Ziel nicht erreichbar: Netzwerkpfad nicht gefunden" });

        var c = Compare(Full(), newer);
        AssertNothingGone(c);
        Assert.Equal(["ZT01", "ZT03", "ZT03", "ZT05", "ZT08"], Rules(c.UncheckedFindings));
        Assert.Equal([Share, Share + @"\QC", Share + @"\QC\Tief"], c.UncheckedFolders);
        Assert.StartsWith("Nicht vergleichbar: 5 Befunde und 3 Ordner aus dem älteren Lauf.", Assert.Single(ComparisonNotes.Of(c)));
    }

    [Theory]
    [InlineData(@"\\SRV")]
    [InlineData(@"//srv/")]
    public void Server_ohne_Freigabeliste_ergibt_nichts_Behobenes(string errorPath)
    {
        // Gar kein Ordner im Lauf, nur der Fehler am Server
        var older = Full();
        var newer = new ScanBuilder();
        older.Scan.Request = newer.Scan.Request = new ScanRequest { Targets = [@"\\SRV"] };
        newer.Scan.Errors.Add(new ScanError(errorPath, "Freigaben nicht lesbar"));

        var c = Compare(older, newer);
        AssertNothingGone(c);
        Assert.Equal(5, c.UncheckedFindings.Count);
        Assert.Equal(3, c.UncheckedFolders.Count);
    }

    /// <summary>\\SRV als Ziel, Freigabeliste gelesen; „Offen“ gibt es nur auf Wunsch. Die Kontendatenbank des Servers war nicht lesbar.</summary>
    private static ScanBuilder WholeServer(bool open, params string[] targets)
    {
        var b = new ScanBuilder().WithShare(new ShareAce(S.Everyone, ShareAccess.Lesen, false));
        b.Scan.Request = new ScanRequest { Targets = [@"\\SRV", .. targets] };
        b.Folder("", 0, Allow(S.Everyone, S.Read));
        // Unter demselben Pfad wie ein Fehler der Freigabeliste
        b.Scan.Errors.Add(new ScanError(@"\\SRV", "Lokale Konten nicht lesbar: Zugriff verweigert"));
        if (!open) return b;
        b.Scan.Shares.Add(new ShareInfo { Server = "SRV", Name = "Offen", Permissions = [EveryoneFull] });
        var root = new FolderNode { Path = @"\\SRV\Offen", ShareUnc = @"\\SRV\Offen", OwnerSid = S.Administrators };
        root.Aces.Add(Allow(S.Everyone, S.Modify));
        b.Scan.Folders.Add(root);
        return b;
    }

    [Theory]
    [InlineData]
    [InlineData(@"\\SRV\Daten")] // „Daten“ zusätzlich einzeln genannt: Von der Liste zeugt dann noch „Weitere“
    public void Kontenfehler_am_Server_ist_kein_Fehler_der_Freigabeliste(params string[] targets)
    {
        ScanBuilder Run(bool open)
        {
            var b = WholeServer(open, targets);
            b.Scan.Folders.Add(new FolderNode { Path = @"\\SRV\Weitere", ShareUnc = @"\\SRV\Weitere", OwnerSid = S.Administrators });
            return b;
        }
        var added = Compare(Run(false), Run(true));
        Assert.Equal([(@"\\SRV\Offen", ChangeKind.Hinzugefuegt)], added.ShareChanges.Select(s => (s.Share, s.Kind)));
        Assert.Equal(["ZT01", "ZT08"], Rules(added.NewFindings));
        Assert.Equal(0, added.NewFindingsNotCheckedBefore);

        var removed = Compare(Run(true), Run(false));
        Assert.Equal([(@"\\SRV\Offen", ChangeKind.Entfernt)], removed.ShareChanges.Select(s => (s.Share, s.Kind)));
        Assert.Equal(["ZT01", "ZT08"], Rules(removed.ResolvedFindings));
        Assert.Equal([@"\\SRV\Offen"], removed.FoldersRemoved);
        Assert.Empty(removed.UncheckedFindings);
        Assert.Empty(removed.UncheckedFolders);
        Assert.Empty(ComparisonNotes.Of(removed));
    }

    [Fact]
    public void Einzeln_genannte_Freigabe_belegt_keine_gelesene_Freigabeliste()
    {
        // „Daten“ steht als eigenes Ziel da; ob der Fehler am Server die Liste betraf, lässt sich nicht sagen
        var c = Compare(WholeServer(true, Share), WholeServer(false, Share));
        AssertNothingGone(c);
        Assert.Empty(c.ShareChanges);
        Assert.Equal(["ZT01", "ZT08"], Rules(c.UncheckedFindings));
        Assert.Equal([@"\\SRV\Offen"], c.UncheckedFolders);
    }

    [Fact]
    public void Kontenfehler_an_einem_Server_ohne_Freigabeliste_im_Umfang_verhindert_kein_Behoben()
    {
        // Ziel ist ein lokaler Ordner bzw. ein DFS-Pfad: Nach der Freigabeliste von PC wird nie gefragt, ein Fehler dort meint die Konten
        static ScanBuilder Run(bool shared)
        {
            var b = new ScanBuilder();
            b.Scan.Request = new ScanRequest { Targets = [@"\\FIRMA\dfs"] };
            b.Scan.Errors.Add(new ScanError(@"\\PC", "Lokale Konten nicht lesbar: Zugriff verweigert"));
            var root = new FolderNode { Path = @"\\FIRMA\dfs", ShareUnc = @"\\PC\Neu", OwnerSid = S.Administrators };
            root.Aces.Add(Allow(S.Administrators, S.Full));
            b.Scan.Folders.Add(root);
            b.Scan.Shares.Add(new ShareInfo { Server = "PC", Name = "Neu", Permissions = [new ShareAce(S.Everyone, ShareAccess.Lesen, false)] });
            // Bisher führte eine Verknüpfung auf \\PC\Alt
            if (shared) b.Scan.Shares.Add(new ShareInfo { Server = "PC", Name = "Alt", Permissions = [EveryoneFull] });
            return b;
        }
        var c = Compare(Run(true), Run(false));
        Assert.Equal([("ZT08", @"\\PC\Alt")], c.ResolvedFindings.Select(f => (f.RuleId, f.Path)));
        Assert.Empty(c.UncheckedFindings);
    }

    [Fact]
    public void Ordner_nicht_auflistbar_ergibt_darunter_nichts_Behobenes()
    {
        var newer = new ScanBuilder().User(Max, @"T\max").WithShare(EveryoneFull);
        newer.Folder("", 0, Allow(S.Everyone, S.Modify));
        // Die Rechte von QC sind gelesen (max nur noch Lesen), der Inhalt nicht
        newer.Folder(@"\QC", 1, Allow(Max, S.Read), Allow(S.Everyone, S.Modify, inherited: true)).Error = "Inhalt nicht auflistbar: Zugriff verweigert";

        var c = Compare(Full(), newer);
        Assert.Equal([("ZT05", Share + @"\QC")], c.ResolvedFindings.Select(f => (f.RuleId, f.Path)));
        Assert.Empty(c.FoldersRemoved);
        Assert.Equal([("ZT03", Share + @"\QC\Tief")], c.UncheckedFindings.Select(f => (f.RuleId, f.Path)));
        Assert.Equal([Share + @"\QC\Tief"], c.UncheckedFolders);
        Assert.Contains(c.AceChanges, a => a.Path == Share + @"\QC" && a.Kind == ChangeKind.Geaendert);
    }

    [Fact]
    public void Geloeschte_Freigabe_ohne_Fehler_bleibt_behoben()
    {
        // Der Server hat seine Freigaben genannt, „Daten“ ist nicht mehr dabei
        var newer = new ScanBuilder();
        newer.Scan.Shares.Add(new ShareInfo { Server = "SRV", Name = "Neu", Permissions = [EveryoneFull] });
        newer.Scan.Folders.Add(new FolderNode { Path = @"\\SRV\Neu", ShareUnc = @"\\SRV\Neu", OwnerSid = S.Administrators });
        var older = Full();
        older.Scan.Request = newer.Scan.Request = new ScanRequest { Targets = [@"\\SRV"] };

        var c = Compare(older, newer);
        Assert.Equal(["ZT01", "ZT03", "ZT03", "ZT05", "ZT08"], Rules(c.ResolvedFindings));
        Assert.Equal(3, c.FoldersRemoved.Count);
        Assert.Empty(c.UncheckedFindings);
        Assert.Empty(c.UncheckedFolders);
        Assert.Empty(ComparisonNotes.Of(c));
    }

    [Fact]
    public void Aufgehobene_Ausnahme_unter_lesbarem_Ordner_bleibt_behoben()
    {
        var newer = new ScanBuilder().User(Max, @"T\max").WithShare(EveryoneFull);
        newer.Folder("", 0, Allow(S.Everyone, S.Modify));
        var c = Compare(Full(), newer);
        Assert.Equal(["ZT03", "ZT03", "ZT05"], Rules(c.ResolvedFindings));
        Assert.Equal([Share + @"\QC", Share + @"\QC\Tief"], c.FoldersRemoved);
        Assert.Empty(c.UncheckedFindings);
    }

    [Fact]
    public void Lauf_mit_anderen_Zielen_behebt_ausserhalb_nichts()
    {
        // Auf der Seite „Vergleich“ frei gewählt: Der neuere Lauf hat \\SRV\Daten nie angesehen
        var newer = new ScanBuilder();
        newer.Scan.Request = new ScanRequest { Targets = [@"\\SRV\Neu"] };
        newer.Scan.Folders.Add(new FolderNode { Path = @"\\SRV\Neu", OwnerSid = S.Administrators });
        var c = Compare(Full(), newer);
        AssertNothingGone(c);
        Assert.Equal(5, c.UncheckedFindings.Count);
    }

    [Theory]
    [InlineData(".")]            // Freigabeliste dieses Rechners nicht lesbar
    [InlineData(@"\\TEST-PC\X")] // nur der lokale Pfad dieser Freigabe nicht lesbar
    public void Lokale_Freigaben_nicht_lesbar_ergibt_nichts_Behobenes(string errorPath)
    {
        static ScanBuilder Run()
        {
            var b = new ScanBuilder().User(Max, @"T\max");
            b.Scan.Request = new ScanRequest { Targets = ["."] };
            return b;
        }
        var older = Run();
        older.Scan.Shares.Add(new ShareInfo { Server = "TEST-PC", Name = "X", LocalPath = @"D:\X\", Permissions = [EveryoneFull] });
        older.LocalFolder(@"D:\X", 0, Allow(Max, S.Full)).ShareUnc = @"\\TEST-PC\X";
        var newer = Run();
        newer.Scan.Errors.Add(new ScanError(errorPath, "Zugriff verweigert"));

        var c = Compare(older, newer);
        AssertNothingGone(c);
        Assert.Equal(["ZT03", "ZT05", "ZT08"], Rules(c.UncheckedFindings));

        // Gegenprobe: Liste gelesen, Freigabe nicht mehr da
        older.Scan.Findings.Clear();
        var gone = Compare(older, Run());
        Assert.Equal(["ZT03", "ZT05", "ZT08"], Rules(gone.ResolvedFindings));
    }

    // ---------- Freigabe-Rechte ----------

    [Fact]
    public void Freigabe_Rechte_nicht_mehr_lesbar_ist_nicht_behoben()
    {
        var older = Full().Orphan(Sid(1300));
        older.Scan.Shares[0].Permissions.Add(new ShareAce(Sid(1300), ShareAccess.Lesen, false));
        older.Folder(@"\Alt", 1, Allow(Sid(1300), S.Read));
        var newer = Full();
        newer.Scan.Shares[0] = newer.Scan.Shares[0] with { PermissionsReadable = false, Permissions = [] };

        var c = Compare(older, newer);
        // An der Freigabe lässt sich nichts sagen, am Ordner \Alt schon: Dort steht der Eintrag nicht mehr
        Assert.Equal([("ZT04", Share), ("ZT08", Share)], c.UncheckedFindings.Select(f => (f.RuleId, f.Path)).Order());
        Assert.Equal([("ZT04", Share + @"\Alt")], c.ResolvedFindings.Select(f => (f.RuleId, f.Path)));
        Assert.Equal(["ZT13"], Rules(c.NewFindings));
    }

    [Fact]
    public void Freigabe_ueber_einem_nicht_erreichbaren_Unterordner_ist_nicht_behoben()
    {
        // Ziel ist ein Unterordner: Die Freigabe selbst steht in keinem Fehler
        static ScanBuilder Run()
        {
            var b = new ScanBuilder();
            b.Scan.Request = new ScanRequest { Targets = [Share + @"\QC"] };
            return b;
        }
        var older = Run().WithShare(EveryoneFull);
        older.Folder(@"\QC", 0, Allow(S.Administrators, S.Full));
        var newer = Run();
        newer.Scan.Folders.Add(new FolderNode { Path = Share + @"\QC", Error = "Ziel nicht erreichbar" });
        var c = Compare(older, newer);
        AssertNothingGone(c);
        Assert.Equal(["ZT08"], Rules(c.UncheckedFindings));
    }

    // ---------- Konten ----------

    /// <summary>Ein Ordner mit verwaistem, deaktiviertem und gewöhnlichem Konto, leerer Gruppe und einer Person als Besitzer.</summary>
    private static ScanBuilder Accounts(bool verifiable, bool entries = true)
    {
        var b = new ScanBuilder();
        foreach (var (rid, kind, disabled) in new[] { (7, PrincipalKind.Verwaist, false), (8, PrincipalKind.Benutzer, true), (9, PrincipalKind.Benutzer, false) })
            b.Scan.Principals[Sid(rid)] = new Principal
            {
                Sid = Sid(rid), Name = verifiable ? $@"T\k{rid}" : Sid(rid),
                Kind = verifiable ? kind : PrincipalKind.Unbekannt, IsDisabled = verifiable && disabled,
            };
        b.Group(Sid(10), @"T\Leer");
        b.Scan.Principals[Sid(10)].MembersUnknown = !verifiable;
        var node = new FolderNode { Path = Share, ShareUnc = Share, OwnerSid = Sid(9) };
        if (entries) foreach (var rid in new[] { 7, 8, 10 }) node.Aces.Add(Allow(Sid(rid), S.Read));
        else node.Aces.Add(Allow(S.Administrators, S.Full));
        b.Scan.Folders.Add(node);
        return b;
    }

    [Fact]
    public void Konto_nicht_mehr_pruefbar_ist_nicht_behoben()
    {
        // Domäne oder Server beim zweiten Lauf nicht erreichbar: Die Einträge stehen noch da, nur die Kontoart fehlt
        var c = Compare(Accounts(verifiable: true), Accounts(verifiable: false));
        AssertNothingGone(c);
        Assert.Equal(["ZT03", "ZT04", "ZT10", "ZT11", "ZT12"], Rules(c.UncheckedFindings));
    }

    [Fact]
    public void Entfernter_Eintrag_ist_behoben_auch_wenn_das_Konto_nicht_pruefbar_ist()
    {
        var c = Compare(Accounts(verifiable: true), Accounts(verifiable: false, entries: false));
        Assert.Equal(["ZT03", "ZT04", "ZT11", "ZT12"], Rules(c.ResolvedFindings));
        Assert.Equal(["ZT10"], Rules(c.UncheckedFindings)); // Besitzer ist das Konto noch
    }

    [Fact]
    public void Weniger_Rechte_fuer_ein_nicht_pruefbares_Konto_sind_behoben()
    {
        // ZT05 hängt nicht an der Kontoart: Aus Vollzugriff ist Lesen geworden, egal wer dahintersteckt
        static ScanBuilder Run(FileRights rights)
        {
            var b = new ScanBuilder();
            b.Folder("", 0, Allow(Sid(7), rights));
            return b;
        }
        Assert.Equal(["ZT05"], Rules(Compare(Run(S.Full), Run(S.Read)).ResolvedFindings));
    }

    [Fact]
    public void Abweichende_Vererbung_ist_ohne_lesbaren_Elternordner_nicht_behoben()
    {
        static ScanBuilder Run(bool parentReadable)
        {
            var b = new ScanBuilder();
            b.Folder("", 0, Allow(S.Administrators, S.Full));
            var parent = b.Folder(@"\A", 1, Allow(Sid(2000), S.Read), Allow(S.Administrators, S.Full, inherited: true));
            if (!parentReadable) { parent.Error = "Zugriff verweigert"; parent.Aces.Clear(); }
            b.Folder(@"\A\B", 2, Allow(Sid(2001), S.Read, inherited: true)).InheritanceDiffers = parentReadable;
            return b;
        }
        var c = Compare(Run(true), Run(false));
        Assert.Equal(["ZT14"], Rules(c.UncheckedFindings));
        Assert.Empty(c.ResolvedFindings);
    }

    // ---------- Der ältere Lauf konnte nicht nachsehen ----------

    [Fact]
    public void Neue_Befunde_wo_der_aeltere_Lauf_nichts_pruefen_konnte_bleiben_neu_mit_Hinweis()
    {
        var older = new ScanBuilder();
        older.Scan.Folders.Add(new FolderNode { Path = Share, Error = "Ziel nicht erreichbar: Netzwerkpfad nicht gefunden" });

        var c = Compare(older, Full());
        Assert.Equal(["ZT01", "ZT03", "ZT03", "ZT05", "ZT08"], Rules(c.NewFindings));
        Assert.Equal(5, c.NewFindingsNotCheckedBefore);
        Assert.Equal(["ZT09"], Rules(c.ResolvedFindings)); // die Wurzel ist jetzt lesbar
        Assert.Equal("5 neue Befunde liegen dort, wo der ältere Lauf nichts prüfen konnte – sie können schon vorher bestanden haben.",
            Assert.Single(ComparisonNotes.Of(c)));

        // Wirklich neu: kein Hinweis
        var empty = new ScanBuilder().WithShare(EveryoneFull);
        empty.Folder("", 0, Allow(S.Administrators, S.Full));
        Assert.Equal(0, Compare(empty, Full()).NewFindingsNotCheckedBefore);
    }

    // ---------- Gruppen, deren Mitglieder nur ein Lauf kennt ----------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Unbekannte_Mitglieder_ergeben_keine_Zugriffsaenderung(bool olderUnknown)
    {
        static ScanBuilder Run(bool unknown, FileRights direct)
        {
            // max ist über die unlesbare Gruppe auch in „Alle“; eva hat ihr Recht direkt
            var b = new ScanBuilder().User(Max, @"T\max").User(Sid(1108), @"T\eva")
                .Group(Sid(2000), @"T\Labor", unknown ? [] : [Max]).Group(Sid(2001), @"T\Alle", Sid(2000));
            b.Scan.Principals[Sid(2000)].MembersUnknown = unknown;
            b.Folder("", 0, Allow(Sid(2000), S.Modify), Allow(Sid(2001), S.Read), Allow(Sid(1108), direct));
            return b;
        }
        var c = Compare(Run(olderUnknown, S.Read), Run(!olderUnknown, S.Modify));
        // Echte Änderungen an anderer Stelle bleiben sichtbar
        Assert.Equal([new AccessChange(Share, Sid(1108), AccessLevel.Lesen, AccessLevel.Aendern)], c.AccessChanges);
        Assert.Equal([Sid(2000)], c.GroupsNotCompared);
        Assert.Equal("Die Mitglieder von 1 Gruppe waren nur in einem der Läufe vollständig lesbar – Rechte über sie sind nicht verglichen.",
            Assert.Single(ComparisonNotes.Of(c)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Gruppe_die_ein_Lauf_gar_nicht_zuordnen_konnte_ergibt_keine_Zugriffsaenderung(bool olderUnknown)
    {
        // Domäne nicht erreichbar: Die Gruppe steht als „Unbekannt“ im Lauf, ohne Mitglieder und ohne „Mitglieder unbekannt“
        static ScanBuilder Run(bool unknown)
        {
            var b = new ScanBuilder().User(Max, @"T\max").Group(Sid(2000), @"T\Labor", Max);
            if (unknown) b.Scan.Principals[Sid(2000)] = new Principal { Sid = Sid(2000), Name = Sid(2000), Kind = PrincipalKind.Unbekannt };
            b.Folder("", 0, Allow(Sid(2000), S.Modify));
            return b;
        }
        var c = Compare(Run(olderUnknown), Run(!olderUnknown));
        Assert.Empty(c.AccessChanges);
        Assert.Empty(c.MembershipChanges);
        Assert.Equal([Sid(2000)], c.GroupsNotCompared);
        Assert.StartsWith("Die Mitglieder von 1 Gruppe waren nur in einem der Läufe vollständig lesbar", Assert.Single(ComparisonNotes.Of(c)));
    }

    [Fact]
    public void Geloeschte_Gruppe_nimmt_ihren_Mitgliedern_den_Zugriff()
    {
        // Verwaist heißt: sicher gelöscht. Dann ist der Zugriff wirklich weg
        static ScanBuilder Run(bool deleted)
        {
            var b = new ScanBuilder().User(Max, @"T\max").Group(Sid(2000), @"T\Labor", Max);
            if (deleted) b.Orphan(Sid(2000));
            b.Folder("", 0, Allow(Sid(2000), S.Modify));
            return b;
        }
        var c = Compare(Run(false), Run(true));
        Assert.Equal([new AccessChange(Share, Max, AccessLevel.Aendern, AccessLevel.Keine)], c.AccessChanges);
        Assert.Empty(ComparisonNotes.Of(c));
    }

    private const string IncompleteNote = "Die Mitglieder von 1 Gruppe waren in keinem der Läufe vollständig lesbar. Verglichen sind nur die gelesenen: "
        + "Änderungen über sie können fehlen oder nur daher kommen, dass nicht dieselben Mitglieder lesbar waren.";

    /// <summary>
    /// VORDEFINIERT\Administratoren eines Laufs über mehrere Server, von denen einer seine Konten nie hergibt: Bekannt sind nur die
    /// Mitglieder der anderen. <paramref name="right"/> null = kein Eintrag, die Gruppe kommt im Lauf dann gar nicht vor.
    /// </summary>
    private static ScanBuilder PartlyRead(FileRights? right, params string[] members)
    {
        var b = new ScanBuilder().User(Max, @"T\max").User(Sid(1108), @"T\eva");
        var node = b.Folder("", 0, Allow(Max, S.Read), Allow(Sid(1108), S.Read));
        if (right is not { } rights) return b;
        node.Aces.Add(Allow(S.Administrators, rights));
        b.Group(S.Administrators, @"VORDEFINIERT\Administratoren", members).Scan.Principals[S.Administrators].MembersUnknown = true;
        return b;
    }

    [Theory]
    [InlineData(false)] // von den lesbaren Servern hatte vorher keiner ein Mitglied
    [InlineData(true)]
    public void Neues_Mitglied_einer_nur_teilweise_gelesenen_Gruppe_steht_im_Vergleich(bool others)
    {
        string[] before = others ? [Sid(1108)] : [];
        var c = Compare(PartlyRead(S.Full, before), PartlyRead(S.Full, [.. before, Max]));
        Assert.Equal([new AccessChange(Share, Max, AccessLevel.Lesen, AccessLevel.Vollzugriff)], c.AccessChanges);
        Assert.Equal([new MembershipChange(S.Administrators, Max, ChangeKind.Hinzugefuegt)], c.MembershipChanges);
        Assert.True(c.HasChanges);
        // Vollständig ist das nicht – das steht dabei
        Assert.Empty(c.GroupsNotCompared);
        Assert.Equal([S.Administrators], c.GroupsIncomplete);
        Assert.Equal(IncompleteNote, Assert.Single(ComparisonNotes.Of(c)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // die Gruppe steht erst seit dem neueren Lauf am Ordner
    public void Neues_Recht_einer_nur_teilweise_gelesenen_Gruppe_steht_im_Vergleich(bool knownBefore)
    {
        var c = Compare(PartlyRead(knownBefore ? S.Read : null, Max), PartlyRead(S.Modify, Max));
        Assert.Equal([new AccessChange(Share, Max, AccessLevel.Lesen, AccessLevel.Aendern)], c.AccessChanges);
        Assert.Empty(c.MembershipChanges);
        Assert.Equal([S.Administrators], c.GroupsIncomplete);
        Assert.Equal(IncompleteNote, Assert.Single(ComparisonNotes.Of(c)));
    }

    [Fact]
    public void Nie_lesbare_Gruppe_ergibt_nur_den_Hinweis_ohne_Gruppenaufloesung_keinen()
    {
        var c = Compare(PartlyRead(S.Full), PartlyRead(S.Full));
        Assert.False(c.HasChanges);
        Assert.Equal(IncompleteNote, Assert.Single(ComparisonNotes.Of(c)));

        // Ohne Auflösung bestellt: Dann ist jede Gruppe „unbekannt“, das sagt schon der Lauf
        ScanBuilder[] runs = [PartlyRead(S.Full), PartlyRead(S.Full)];
        foreach (var run in runs) run.Scan.Request = run.Scan.Request with { ResolveGroups = false };
        Assert.Empty(ComparisonNotes.Of(Compare(runs[0], runs[1])));
    }

    // ---------- Ausgabe ----------

    [Fact]
    public void Berichte_zeigen_nicht_Gepruefte_als_eigene_Zeilen()
    {
        var newer = new ScanBuilder();
        newer.Scan.Folders.Add(new FolderNode { Path = Share, Error = "Ziel nicht erreichbar: Netzwerkpfad nicht gefunden" });
        var c = Compare(Full(), newer);
        var data = ReportDataBuilder.Build(c.Newer, c);

        Assert.Equal((0, 5, 3), (data.Comparison!.ResolvedFindings, data.Comparison.UncheckedFindings, data.Comparison.UncheckedFolders));
        Assert.Equal(5, data.Comparison.Rows.Count(r => r is { Area: ChangeArea.Finding, Change: "Nicht geprüft", After: "" } && r.Before.StartsWith("ZT", StringComparison.Ordinal)));
        Assert.Equal(3, data.Comparison.Rows.Count(r => r is { Area: ChangeArea.Folder, Change: "Nicht geprüft" }));
        Assert.StartsWith("Nicht vergleichbar: ", data.Notes[0].Text);
        Assert.Equal(NoteKind.Warnung, data.Notes[0].Kind);
    }
}
