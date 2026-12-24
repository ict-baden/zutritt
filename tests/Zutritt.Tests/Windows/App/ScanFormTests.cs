// SPDX-License-Identifier: MIT
using Zutritt.Core.Analysis;
using Zutritt.Core.Model;
using Zutritt.Core.Storage;
using Zutritt.Tests.Storage;
using Zutritt.Tests.TestSupport;
using Zutritt.UI;

namespace Zutritt.Tests.Windows.App;

/// <summary>Formular „Neuer Scan“: Einstellungen eines früheren Laufs hinein und unverändert wieder heraus.</summary>
public sealed class ScanFormTests
{
    /// <summary>Jede Option in jeder Stellung, dazu die Grenzen der Tiefe und mehrere Ziele.</summary>
    public static TheoryData<bool, bool, bool, int?, int> Options()
    {
        var data = new TheoryData<bool, bool, bool, int?, int>();
        foreach (var files in new[] { false, true })
            foreach (var groups in new[] { false, true })
                foreach (var skipAdmin in new[] { false, true })
                    foreach (var (depth, deep) in new (int?, int)[] { (null, 3), (0, 1), (6, 12), (12345, 1234) })
                        data.Add(files, groups, skipAdmin, depth, deep);
        return data;
    }

    [Theory]
    [MemberData(nameof(Options))]
    public void Auftrag_kommt_unveraendert_durch_das_Formular(bool files, bool groups, bool skipAdmin, int? depth, int deep)
    {
        foreach (var targets in new string[][] { [@"\\FS01\Labor"], [".", "D:", @"\\FS02", @"D:\Daten; Archiv\Ä b"] })
        {
            var request = new ScanRequest
            {
                Targets = targets, IncludeFiles = files, ResolveGroups = groups, SkipAdminShares = skipAdmin, MaxDepth = depth, DeepInheritanceBreakDepth = deep,
            };

            Assert.True(ScanForm.Of(request).TryBuild(out var again, out var problem), problem);

            Assert.Equal(targets, again.Targets);
            Assert.Equal(request with { Targets = again.Targets }, again);
        }
    }

    [Fact]
    public void Leeres_Formular_hat_die_Vorgaben_eines_Auftrags_und_verlangt_ein_Ziel()
    {
        Assert.Equal(new ScanForm("", IncludeFiles: false, ResolveGroups: true, SkipAdminShares: true, MaxDepth: "", DeepFrom: "3"), ScanForm.Empty);
        Assert.False(ScanForm.Empty.TryBuild(out var request, out var problem));
        Assert.Null(request);
        Assert.Equal(Core.Resources.Strings.Ov_NeedTarget, problem);
    }

    [Theory]
    [InlineData("x", "3", nameof(Core.Resources.Strings.Ov_BadDepth))]
    [InlineData("-1", "3", nameof(Core.Resources.Strings.Ov_BadDepth))]
    [InlineData("", "0", nameof(Core.Resources.Strings.Ov_BadDeepFrom))]
    [InlineData("2", "", nameof(Core.Resources.Strings.Ov_BadDeepFrom))]
    public void Falsche_Zahl_wird_erklaert(string depth, string deep, string text)
    {
        var form = ScanForm.Empty with { Targets = ".", MaxDepth = depth, DeepFrom = deep };
        Assert.False(form.TryBuild(out _, out var problem));
        Assert.Equal(Core.Resources.Strings.ResourceManager.GetString(text, System.Globalization.CultureInfo.CurrentUICulture), problem);
    }

    [Fact]
    public void Getippte_Ziele_werden_bereinigt()
    {
        var form = ScanForm.Empty with { Targets = " D:\\Daten \r\n\r\nd:\\daten\n.\r\n", MaxDepth = " 4 " };
        Assert.True(form.TryBuild(out var request, out _));
        Assert.Equal([@"D:\Daten", "."], request.Targets);
        Assert.Equal(4, request.MaxDepth);
    }

    [Fact]
    public async Task Uebernommene_Einstellungen_finden_den_Vorgaenger_ohne_abweichenden_Umfang()
    {
        using var db = new TestDb();
        using var state = AppState.Open(db.File);
        var older = SampleScan.Create(DateTimeOffset.Now.AddDays(-90));
        older.Request = new ScanRequest
        {
            Targets = [@"\\FS01\Labor", @"\\FS01\QM"], IncludeFiles = true, ResolveGroups = false, SkipAdminShares = false, MaxDepth = 6, DeepInheritanceBreakDepth = 5,
        };
        await state.AdoptAsync(older);

        Assert.True(ScanForm.Of(await state.RequestOfAsync(older.Id)).TryBuild(out var request, out _));
        var newer = SampleScan.Create(DateTimeOffset.Now);
        newer.Request = request;
        await state.AdoptAsync(newer);

        Assert.Equal(older.Id, state.Comparison?.Older.Id);
        Assert.DoesNotContain(ComparisonNotes.Of(state.Comparison!), n => n.Contains("Umfang weicht ab", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Beim_Start_kommen_die_Einstellungen_des_neuesten_Laufs()
    {
        using var db = new TestDb();
        var newest = SampleScan.Create(DateTimeOffset.Now);
        newest.Request = newest.Request with { Targets = [@"\\FS09\Neu"], MaxDepth = 2 };
        using (var store = db.Open())
        {
            using (var empty = AppState.Open(db.File)) Assert.Null(await empty.LastRequestAsync());
            store.Save(newest);
            store.Save(SampleScan.Create(DateTimeOffset.Now.AddDays(-7)));  // später gespeichert, aber älter
        }

        using (var state = AppState.Open(db.File))
        {
            var request = await state.LastRequestAsync();
            Assert.Equal([@"\\FS09\Neu"], request?.Targets);
            Assert.Equal(2, request?.MaxDepth);

            await state.OpenRunAsync(2);
            Assert.Null(await state.LastRequestAsync());  // ein geladener Lauf hat Vorrang
        }

        // Beschädigt: Das Formular bleibt leer, gemeldet wird es erst, wenn jemand genau diesen Lauf will
        using (var raw = TestDb.Raw(db.File)) TestDb.Execute(raw, "UPDATE scan SET request_json = '{' WHERE id = 1;");
        using (var state = AppState.Open(db.File))
        {
            Assert.Null(await state.LastRequestAsync());
            Assert.Equal(Core.ErrorCodes.DatabaseInvalid, (await Assert.ThrowsAsync<ScanStoreException>(() => state.RequestOfAsync(1))).ErrorCode);
            Assert.Equal(Core.ErrorCodes.DatabaseRead, (await Assert.ThrowsAsync<ScanStoreException>(() => state.RequestOfAsync(99))).ErrorCode);
        }

        using var demo = AppState.OpenDemo(strict: false);
        demo.SetScan(null, null);
        Assert.Null(await demo.LastRequestAsync());
    }
}
