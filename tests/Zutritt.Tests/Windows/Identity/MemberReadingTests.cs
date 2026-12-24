// SPDX-License-Identifier: MIT
using System.DirectoryServices.AccountManagement;
using System.Runtime.InteropServices;
using Zutritt.Platform.Windows.Identity;

namespace Zutritt.Tests.Windows.Identity;

/// <summary>
/// Mitglieder einer AD-Gruppe, wenn AccountManagement an einem Mitglied aus einer vertrauten Domäne scheitert: Zerlegen des
/// Attributs „member“ und Zählen der Fehler. Die LDAP-Abfrage selbst braucht eine Domäne mit Vertrauensstellung und ist hier
/// nicht geprüft.
/// </summary>
public sealed class MemberReadingTests
{
    private const string Own = "S-1-5-21-1000000001-1000000002-1000000003";
    private const string Trusted = "S-1-5-21-3000000001-3000000002-3000000003";
    private const string Guid = "<GUID=0c3b1f8a-5a3e-4d0a-9d6b-0f6f2c1f7a11>";

    // ---------- Erweiterte DN ----------

    [Theory]
    [InlineData($"{Guid};<SID={Own}-2001>;CN=Muster\\, Max,OU=Labor,DC=contoso,DC=com", Own + "-2001")]
    [InlineData($"{Guid};<SID={Trusted}-1107>;CN={Trusted}-1107,CN=ForeignSecurityPrincipals,DC=contoso,DC=com", Trusted + "-1107")]
    [InlineData($"<SID={Own}-2002>;CN=nur SID", Own + "-2002")]
    [InlineData($"<sid={Own}-2003>;{Guid};CN=andere Reihenfolge", Own + "-2003")]
    [InlineData($"{Guid};CN=Kontakt,DC=contoso,DC=com", null)]
    [InlineData($"{Guid};CN=Name mit \\<SID={Own}-9999\\>,DC=contoso,DC=com", null)]
    [InlineData($"{Guid};CN=x;<SID={Own}-9999>,DC=contoso,DC=com", null)]
    public void SID_aus_erweiterter_DN(string dn, string? sid) => Assert.Equal(sid, MemberAttribute.SidOf(dn));

    [Theory]
    [InlineData("CN=Muster\\, Max,OU=Labor,DC=contoso,DC=com")] // Server hat die erweiterte Form nicht geliefert
    [InlineData($"{Guid};<SID=01050000>;CN=x")]
    public void Unerwartete_Form_ist_ein_Fehler_keine_kuerzere_Liste(string dn) =>
        Assert.Throws<InvalidOperationException>(() => MemberAttribute.SidOf(dn));

    // ---------- Bereiche ----------

    [Theory]
    [InlineData("member;range=0-1499", 1500)]
    [InlineData("member;Range=1500-2999", 3000)]
    [InlineData("member;range=3000-*", null)]
    [InlineData("member", null)]
    public void Naechster_Bereich(string name, int? next) => Assert.Equal(next, MemberAttribute.NextStart(name));

    [Fact]
    public void Grosse_Gruppe_wird_in_allen_Bereichen_gelesen()
    {
        var values = Enumerable.Range(0, 3200).Select(i => $"dn{i}").ToList();
        var asked = new List<string>();
        var all = MemberAttribute.ReadAll(attribute =>
        {
            asked.Add(attribute);
            int start = int.Parse(attribute["member;range=".Length..^2]);
            var page = values.Skip(start).Take(1500).ToList();
            return ($"member;range={start}-{(start + 1500 >= values.Count ? "*" : $"{start + 1499}")}", page);
        });
        Assert.Equal(values, all);
        Assert.Equal(["member;range=0-*", "member;range=1500-*", "member;range=3000-*"], asked);
    }

    [Fact]
    public void Leere_Gruppe_und_ein_Server_ohne_Fortschritt()
    {
        Assert.Empty(MemberAttribute.ReadAll(_ => null));
        Assert.Throws<InvalidOperationException>(() => MemberAttribute.ReadAll(_ => ("member;range=0-1499", ["dn"])));
    }

    // ---------- Fehler zählen ----------

    private static readonly IReadOnlyList<string> Members = [Own + "-2001", Trusted + "-1107"];

    private static IReadOnlyList<string> Throw(Exception ex) => throw ex;

    [Fact]
    public void Fremde_Mitglieder_schalten_das_eigene_AD_nicht_ab()
    {
        // Bisher zählte jede Gruppe mit einem gelöschten oder nicht erreichbaren Mitglied aus einer vertrauten Domäne gegen das
        // eigene AD: Die Gruppe galt als unlesbar, nach dreien war das ganze AD für fünf Minuten „nicht erreichbar“.
        Exception[] foreign =
        [
            new PrincipalOperationException("fremdes Konto nicht auflösbar"), new PrincipalServerDownException("fremde Domäne antwortet nicht"),
            new PrincipalOperationException("x"), new PrincipalOperationException("y"),
        ];
        foreach (var ex in foreign)
        {
            var health = new DirectoryHealth();
            Assert.Equal(Members, health.ReadMembers(() => Throw(ex), () => Members));
        }

        // Auch zwischen zwei eigenen Fehlern: Die Antwort der eigenen Domäne setzt die Zählung zurück
        var counting = new DirectoryHealth();
        Assert.False(counting.Failed(new PrincipalOperationException("1")));
        Assert.False(counting.Failed(new PrincipalOperationException("2")));
        counting.ReadMembers(() => Throw(foreign[0]), () => Members);
        Assert.False(counting.Failed(new PrincipalOperationException("1")));
        Assert.False(counting.Failed(new PrincipalOperationException("2")));
        Assert.True(counting.Failed(new PrincipalOperationException("3")));
    }

    [Fact]
    public void Ausfall_der_eigenen_Domaene_gilt_sofort()
    {
        var down = new COMException("Der Server ist nicht funktionstüchtig.", unchecked((int)0x8007203A));
        var health = new DirectoryHealth();
        // Beide Wege scheitern: Es zählt der Fehler, den die eigene Domäne meldet
        var ex = Assert.Throws<COMException>(() => health.ReadMembers(() => Throw(new PrincipalOperationException("fremd")), () => Throw(down)));
        Assert.True(health.Failed(ex));
        Assert.True(health.Failed(new PrincipalServerDownException("weg")));
        // Danach beginnt die Zählung neu
        Assert.False(health.Failed(new PrincipalOperationException("1")));
    }

    [Fact]
    public void Der_Weg_der_ging_kommt_beim_naechsten_Mal_zuerst()
    {
        // Sonst wartete jede weitere Gruppe wieder auf die stumme Domäne
        var health = new DirectoryHealth();
        int accounts = 0;
        IReadOnlyList<string> Accounts(Exception? ex) { accounts++; return ex is null ? Members : throw ex; }

        health.ReadMembers(() => Accounts(new PrincipalOperationException("fremd")), () => Members);
        health.ReadMembers(() => Accounts(null), () => Members);
        Assert.Equal(1, accounts);

        // Scheitert dann der direkte Weg, hilft der andere – und ist wieder der erste
        health.ReadMembers(() => Accounts(null), () => Throw(new UnauthorizedAccessException()));
        health.ReadMembers(() => Accounts(null), () => Throw(new UnauthorizedAccessException()));
        Assert.Equal(3, accounts);
    }

    [Fact]
    public void Programmierfehler_werden_nicht_geschluckt() =>
        Assert.Throws<NullReferenceException>(() => new DirectoryHealth().ReadMembers(() => Throw(new NullReferenceException()), () => Members));
}
