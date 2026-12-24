// SPDX-License-Identifier: MIT
using Zutritt.Core.Identity;
using Zutritt.Core.Model;

namespace Zutritt.Tests.Identity;

public class MachineNamesTests
{
    [Theory]
    [InlineData(@"\\FS01\Labor", "FS01")]
    [InlineData(@"\\fs01\Labor\Unter\Ordner", "FS01")]
    [InlineData(@"\\fs01.contoso.com\Labor", "FS01.CONTOSO.COM")]
    [InlineData(@"\\FS01", "FS01")]
    [InlineData(@"\\FS01\", "FS01")]
    [InlineData(@"\\?\UNC\FS01\Labor\x", "FS01")]
    [InlineData(@"//FS01/Labor", "FS01")]
    [InlineData(@"\\10.0.0.5\Daten", "10.0.0.5")]
    public void Server_aus_UNC_Pfad(string path, string server) => Assert.Equal(server, MachineNames.ServerOfPath(path));

    [Theory]
    [InlineData(@"C:\Daten")]
    [InlineData(@"\\?\C:\Daten\sehr\lang")]
    [InlineData(@"\\.\C:\Daten")]
    [InlineData(".")]
    [InlineData("")]
    [InlineData(@"\\localhost\Daten")]
    [InlineData(@"\\127.0.0.1\Daten")]
    [InlineData(@"\\.\")]
    public void Lokale_Pfade_ergeben_diesen_Rechner(string path) => Assert.Null(MachineNames.ServerOfPath(path));

    [Fact]
    public void Eigener_Rechnername_gilt_als_lokal()
    {
        Assert.Null(MachineNames.Normalize(Environment.MachineName.ToLowerInvariant()));
        Assert.Null(MachineNames.ServerOfPath($@"\\{Environment.MachineName}\Freigabe"));
        Assert.Null(MachineNames.Normalize(@"\\."));
        Assert.Null(MachineNames.Normalize("  "));
        Assert.Equal("FS01", MachineNames.Normalize(@"\\fs01"));
    }

    [Theory]
    [InlineData(@"\\FS01\", "FS01")]
    [InlineData(@"  //fs01/ ", "fs01")]
    [InlineData("localhost", "localhost")]
    [InlineData(@"\\", null)]
    [InlineData(" ", null)]
    [InlineData(null, null)]
    public void Servername_ohne_Schraegstriche(string? input, string? expected) => Assert.Equal(expected, MachineNames.Strip(input));

    [Fact]
    public void Rechner_eines_Laufs_in_Reihenfolge_ohne_Doppelte()
    {
        var scan = new ScanResult { Request = new ScanRequest { Targets = [@"\\FS02", ".", @"C:\Daten"] } };
        scan.Shares.Add(new ShareInfo { Server = "fs02", Name = "A" });
        scan.Shares.Add(new ShareInfo { Server = Environment.MachineName, Name = "B" });
        scan.Folders.Add(new FolderNode { Path = @"\\FS03\C" });
        scan.Folders.Add(new FolderNode { Path = @"D:\Lokal", ShareUnc = @"\\FS04\Lokal" });

        Assert.Equal(["FS02", null, "FS03", "FS04"], MachineNames.Of(scan));
    }

    [Fact]
    public void DFS_zaehlt_der_Server_der_Zielfreigabe_nicht_der_Namensraum()
    {
        // „contoso.com“ antwortet als Domänencontroller – seine VORDEFINIERT-Mitglieder mischten sich unter die von FS01
        var scan = new ScanResult { Request = new ScanRequest { Targets = [@"\\contoso.com\daten\Labor"] } };
        scan.Shares.Add(new ShareInfo { Server = "FS01", Name = "Labor" });
        scan.Folders.Add(new FolderNode { Path = @"\\contoso.com\daten\Labor", ShareUnc = @"\\FS01\Labor" });
        scan.Folders.Add(new FolderNode { Path = @"\\contoso.com\daten\Labor\QC", Depth = 1, ShareUnc = @"\\FS01\Labor" });
        Assert.Equal(["FS01"], MachineNames.Of(scan));

        // Zweites Ziel unter demselben Namensraum nicht erreichbar: keine Freigabe bekannt, trotzdem nicht der Domänencontroller
        scan.Folders.Add(new FolderNode { Path = @"\\CONTOSO.COM\daten\Weg", Error = "Ziel nicht erreichbar" });
        Assert.Equal(["FS01"], MachineNames.Of(scan));
    }

    [Fact]
    public void DFS_Wurzel_auf_einem_Dateiserver_bleibt_dabei()
    {
        // Der Namensraum liegt auf FS01 selbst: Seine eigenen Ordner gehören FS01, die hinter der Verknüpfung FS02
        var scan = new ScanResult { Request = new ScanRequest { Targets = [@"\\FS01\dfs", @"C:\Daten"] } };
        scan.Shares.Add(new ShareInfo { Server = "FS01", Name = "dfs" });
        scan.Shares.Add(new ShareInfo { Server = "FS02", Name = "Labor" });
        scan.Folders.Add(new FolderNode { Path = @"\\FS01\dfs", ShareUnc = @"\\FS01\dfs" });
        scan.Folders.Add(new FolderNode { Path = @"\\FS01\dfs\Labor", Depth = 1, ShareUnc = @"\\FS02\Labor" });
        scan.Folders.Add(new FolderNode { Path = @"C:\Daten" });
        Assert.Equal([null, "FS01", "FS02"], MachineNames.Of(scan));
    }

    [Fact]
    public void Leerer_Lauf_gilt_als_dieser_Rechner() => Assert.Equal([null], MachineNames.Of(new ScanResult()));
}
