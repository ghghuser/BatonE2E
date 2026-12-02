using System.IO;
using System.Windows;
using System.Windows.Threading;
using BatonE2E.Core;
using BatonE2E.Core.Config;
using BatonE2E.Core.Logging;

namespace BatonE2E.Gui;

public partial class App : Application
{
    public static string ConfigPath { get; } = Path.Combine(AppContext.BaseDirectory, "config.json");

    /// <summary>起動中の印（プロセスが終わると解放される）。</summary>
    private Mutex? _instance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;

        var settings = AppSettings.Load(ConfigPath, out var corrupted);
        Loc.Load(Path.Combine(AppContext.BaseDirectory, "Lang"), Loc.Resolve(settings.Language));
        AppTheme.Apply(settings.Theme);

        // 多重起動の警告。名前付きミューテックスが既にあれば、別のBatonE2Eが動いている
        _instance = new Mutex(false, "BatonE2E.Instance", out var first);
        if (!first)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;   // 確認の画面を閉じただけで終了しないようにする
            System.Media.SystemSounds.Exclamation.Play();      // 警告音（利用者の要望。他の確認ダイアログは鳴らさない）
            if (!ConfirmDialog.Ask(null, Loc.Get("gui.multi.confirm"), AppInfo.Name, true))
            {
                Shutdown();
                return;
            }
        }
        AppLog.ToConsole = false;
        AppLog.FilePath = settings.LogToFile ? Path.Combine(AppContext.BaseDirectory, "BatonE2E.log") : null;

        var main = new MainWindow(settings, corrupted);
        MainWindow = main;
        ShutdownMode = ShutdownMode.OnLastWindowClose;
        main.Show();
    }

    private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "BatonE2E-crash.log"), e.Exception.ToString()); } catch { /* 書けなくても続行 */ }
        AppLog.Error(Loc.Get("gui.err.crash", e.Exception.Message));
        MessageBox.Show(Loc.Get("gui.err.crash", e.Exception.Message), AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
