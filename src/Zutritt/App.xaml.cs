// SPDX-License-Identifier: MIT
using System.Windows;
using System.Windows.Threading;
using Zutritt.Cli;
using Zutritt.Core;
using Zutritt.Core.Diagnostics;
using Zutritt.UI;
using Zutritt.UI.Theme;
using Zutritt.Core.Resources;

namespace Zutritt;

public partial class App : Application
{
    private readonly StartOptions _options;
    private AppState? _state;

    internal App(StartOptions options) => _options = options;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;
        AppDiagnostics.Start(_options.Mode switch
        {
            AppMode.Demo => "Oberfläche mit Demo-Daten",
            AppMode.Screenshots => "Screenshots",
            AppMode.Benchmark => "Messung",
            _ => _options.DatabasePath.Length > 0 ? "Oberfläche mit anderer Datenbank" : "Oberfläche",
        });

        if (_options.Mode is AppMode.Screenshots or AppMode.Benchmark)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ConsoleSession.Attach();
            Dispatcher.InvokeAsync(RunOffscreenAsync);
            return;
        }

        ShutdownMode = ShutdownMode.OnMainWindowClose;
        ThemeManager.Initialize();
        _state = _options.Mode == AppMode.Demo ? AppState.OpenDemo(strict: false)
            : _options.DatabasePath.Length > 0 ? AppState.OpenOther(_options.DatabasePath) : AppState.Open();
        var window = new MainWindow(_state);
        MainWindow = window;
        window.Show();
    }

    private async Task RunOffscreenAsync()
    {
        int code;
        try
        {
            code = _options.Mode == AppMode.Benchmark
                ? await Benchmark.RunAsync(_options.ScreenshotFolder, _options.BenchmarkFolders, _options.BenchmarkPeople)
                : await Screenshots.RunAsync(_options.ScreenshotFolder, _options.Theme);
        }
        catch (Exception ex)
        {
            // Bewusst nicht verschluckt: Fehler (auch fehlende Core-Bausteine) sichtbar melden und mit 3 enden
            Console.Error.WriteLine($"{(_options.Mode == AppMode.Benchmark ? "Messung" : "Screenshots")} fehlgeschlagen: {ex}");
            code = CommandLine.ExitError;
        }
        Shutdown(code);
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Niemals wegen eines Fehlers abstürzen – stattdessen freundlich melden (und für den Support vermerken).
        e.Handled = true;
        Log.Error("Unerwarteter Fehler in der Oberfläche", e.Exception, withStack: true);
        if (_options.Mode is AppMode.Screenshots or AppMode.Benchmark)
        {
            Console.Error.WriteLine($"{(_options.Mode == AppMode.Benchmark ? "Messung" : "Screenshots")} fehlgeschlagen: {e.Exception}");
            Shutdown(CommandLine.ExitError);
            return;
        }
        _state?.Report(NoticeKind.Error, Texts.Format(Strings.App_UnexpectedError, ErrorCodes.Describe(e.Exception)));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log.Info($"Ende (Exitcode {e.ApplicationExitCode})");
        _state?.Dispose();
        base.OnExit(e);
    }
}
