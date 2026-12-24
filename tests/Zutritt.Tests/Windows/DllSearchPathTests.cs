// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Zutritt.Cli;
using Zutritt.Platform.Windows;
using Zutritt.Tests.TestSupport;

namespace Zutritt.Tests.Windows;

/// <summary>
/// Zutritts eigene Aufrufe laden Windows-DLLs nur aus System32. Ohne die Vorgabe sucht .NET zuerst neben dem Programm: Eine
/// dort abgelegte netapi32.dll (Download-Ordner, Freigabe) liefe mit den Rechten des Administrators, der die Einzeldatei startet.
/// </summary>
public sealed class DllSearchPathTests
{
    [Theory]
    [InlineData(typeof(WindowsPlatform))]
    [InlineData(typeof(CommandLine))]
    public void Windows_DLLs_nur_aus_System32(Type type)
    {
        var attribute = type.Assembly.GetCustomAttribute<DefaultDllImportSearchPathsAttribute>();

        Assert.NotNull(attribute);
        Assert.Equal(DllImportSearchPath.System32, attribute.Paths);
    }

    [Fact]
    public void Untergeschobene_netapi32_neben_dem_Programm_wird_nicht_geladen()
    {
        using var folder = new TempFolder();
        var planted = Path.Combine(folder.Path, "netapi32.dll");
        File.Copy(Path.Combine(Environment.SystemDirectory, "netapi32.dll"), planted);
        var platform = Path.Combine(folder.Path, Path.GetFileName(typeof(WindowsPlatform).Assembly.Location));
        File.Copy(typeof(WindowsPlatform).Assembly.Location, platform);

        var (loaded, context) = CallNetApiFrom(platform, planted);

        // Entladen, sonst bliebe der Ordner bis zum Ende des Testlaufs gesperrt
        for (var i = 0; i < 10 && context.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.False(loaded, "netapi32.dll neben dem Programm wurde geladen");
    }

    /// <summary>Lädt die Bibliothek aus dem Ordner in einen eigenen Kontext, ruft netapi32 auf und sieht nach, woher die DLL kam.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (bool PlantedLoaded, WeakReference Context) CallNetApiFrom(string assembly, string planted)
    {
        var context = new AssemblyLoadContext("DLL-Suche", isCollectible: true);
        try
        {
            var native = context.LoadFromAssemblyPath(assembly).GetType("Zutritt.Platform.Windows.Scanning.Native", throwOnError: true)!;
            var free = native.GetMethod("NetApiBufferFree", BindingFlags.Public | BindingFlags.Static)!;
            Assert.Equal(0, free.Invoke(null, [(nint)0]));  // ohne Puffer nichts zu tun, lädt aber die DLL
            using var process = Process.GetCurrentProcess();
            var loaded = process.Modules.Cast<ProcessModule>().Any(m => string.Equals(m.FileName, planted, StringComparison.OrdinalIgnoreCase));
            return (loaded, new WeakReference(context));
        }
        finally
        {
            context.Unload();
        }
    }
}
