using EchoType.Windows;
using Microsoft.Win32;
using System.Security.Cryptography;
using System.Text;
using Forms = System.Windows.Forms;

namespace EchoType.App;

public partial class App : Application
{
    private Mutex? _instance;
    private bool _ownsInstance;
    private SecureStore? _store;
    private VoiceInputController? _voice;
    private EchoTypeManagement? _management;
    private Forms.NotifyIcon? _tray;
    private System.Drawing.Icon? _icon;
    private bool _exiting;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Console.OutputEncoding = new UTF8Encoding(false);
        var startup = new StartupOptions(e.Args);
        try
        {
            var options = startup.Resolve();
            var root = options.DataRoot;
            var identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root.ToUpperInvariant())))[..24];
            _instance = new Mutex(false, @"Local\EchoType-" + identity);
            try { _ownsInstance = _instance.WaitOne(0); }
            catch (AbandonedMutexException) { _ownsInstance = true; }
            if (!_ownsInstance)
            {
                if (startup.Smoke || startup.Migrate) throw new InvalidOperationException("EchoType はこの保存先ですでに起動しています。");
                if (!startup.Background && !await EchoTypeManagement.ShowExistingAsync(root))
                    throw new InvalidOperationException("起動済みのEchoTypeの画面を表示できませんでした。");
                Shutdown();
                return;
            }

            var paths = new AgentPaths(root);
            _store = new SecureStore(paths);
            if (startup.Migrate)
            {
                Console.WriteLine(_store.ImportDesktopAgent(options.SourceRoot ?? AgentPaths.LegacyRoot));
                Shutdown();
                return;
            }

            _voice = new(paths, _store, Dispatcher, noAudio: startup.Isolated, monitor: !startup.Isolated);
            if (startup.Smoke)
            {
                await RunUiSmokeAsync(_voice);
                await ExitAsync();
                return;
            }
            CreateTray();
            SystemEvents.SessionSwitch += SessionSwitch;
            _management = new(Dispatcher, root, options.LaunchOrigin,
                _voice.Open, () => _ = ExitAsync(), _voice.ManagementStopBlockReason);
            if (!startup.Background) _voice.Open();
        }
        catch (Exception ex)
        {
            if (startup.Migrate || startup.Isolated || startup.Background) Console.Error.WriteLine("EchoType: " + ex.GetType().Name + " — " + ex.Message);
            else MessageBox.Show(ex.Message, "EchoType", MessageBoxButton.OK, MessageBoxImage.Error);
            await ExitAsync(1);
        }
    }

    private void SessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock)
            Dispatcher.BeginInvoke(() => _voice?.SetSessionLocked(e.Reason == SessionSwitchReason.SessionLock));
    }

    private void CreateTray()
    {
        _icon = AppIcon.CreateTrayIcon();
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("音声入力", null, (_, _) => _voice!.Open());
        menu.Items.Add("設定", null, (_, _) => _voice!.OpenSettings());
        var pause = new Forms.ToolStripMenuItem("一時停止");
        string TrayText() => _voice!.IsPaused ? "EchoType（一時停止中）" : _voice.Settings.Enabled ? "EchoType" : "EchoType（録音キー無効）";
        pause.Click += (_, _) =>
        {
            _voice!.SetPaused(!_voice.IsPaused);
            pause.Text = _voice.IsPaused ? "再開" : "一時停止";
            _tray!.Text = TrayText();
        };
        menu.Items.Add(pause);
        menu.Items.Add("終了", null, async (_, _) => await ExitAsync());
        _tray = new Forms.NotifyIcon { Icon = _icon, Text = TrayText(), ContextMenuStrip = menu, Visible = true };
        _voice!.Status += _ => { if (_tray is { } tray && tray.Text != TrayText()) tray.Text = TrayText(); };
        _tray.DoubleClick += (_, _) => _voice!.Open();
    }

    private async Task ExitAsync(int code = 0)
    {
        if (_exiting) return;
        _exiting = true;
        SystemEvents.SessionSwitch -= SessionSwitch;
        try
        {
            if (_voice is not null) await _voice.StopAsync();
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.GetType().Name); code = 1; }
        finally { Shutdown(code); }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _management?.Dispose();
        if (_tray is not null)
        {
            _tray.Visible = false;
            _tray.ContextMenuStrip?.Dispose();
            _tray.Dispose();
        }
        _icon?.Dispose();
        _store?.Dispose();
        if (_ownsInstance) _instance?.ReleaseMutex();
        _instance?.Dispose();
        base.OnExit(e);
    }
}
