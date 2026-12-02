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
        var migrate = e.Args.Contains("--migrate-desktop-agent");
        var smoke = e.Args.Contains("--smoke-ui");
        var managementSmoke = e.Args.Contains("--smoke-management");
        var isolated = smoke || managementSmoke;
        var background = e.Args.Contains("--startup");
        try
        {
            var options = Parse(e.Args);
            if (isolated && !options.ContainsKey("--data-root"))
                throw new ArgumentException("画面試験には --data-root が必要です。");
            if (migrate && (isolated || background || options.ContainsKey("--open") || options.ContainsKey("--launch-origin")))
                throw new ArgumentException("移行は単独で実行してください。");
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.GetValueOrDefault("--data-root") ?? AgentPaths.DefaultRoot));
            if (isolated && string.Equals(root, AgentPaths.DefaultRoot, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("画面試験には専用の保存先を指定してください。");
            var identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root.ToUpperInvariant())))[..24];
            _instance = new Mutex(false, @"Local\EchoType-" + identity);
            try { _ownsInstance = _instance.WaitOne(0); }
            catch (AbandonedMutexException) { _ownsInstance = true; }
            if (!_ownsInstance)
            {
                if (smoke || migrate) throw new InvalidOperationException("EchoType はこの保存先ですでに起動しています。");
                if (!background && !await EchoTypeManagement.ShowExistingAsync(root))
                    throw new InvalidOperationException("起動済みのEchoTypeの画面を表示できませんでした。");
                Shutdown();
                return;
            }

            var paths = new AgentPaths(root);
            _store = new SecureStore(paths);
            if (migrate)
            {
                Console.WriteLine(_store.ImportDesktopAgent(options.GetValueOrDefault("--source-root") ?? AgentPaths.LegacyRoot));
                Shutdown();
                return;
            }

            _voice = new(paths, _store, Dispatcher, noAudio: isolated, monitor: !isolated);
            if (smoke)
            {
                await RunUiSmokeAsync(_voice, paths);
                await ExitAsync();
                return;
            }
            CreateTray();
            SystemEvents.SessionSwitch += SessionSwitch;
            _management = new(Dispatcher, root, options.GetValueOrDefault("--launch-origin") ?? "standalone",
                _voice.Open, () => _ = ExitAsync(), _voice.ManagementStopBlockReason);
            if (!background) _voice.Open();
        }
        catch (Exception ex)
        {
            if (migrate || isolated || background) Console.Error.WriteLine("EchoType: " + ex.GetType().Name + " — " + ex.Message);
            else MessageBox.Show(ex.Message, "EchoType", MessageBoxButton.OK, MessageBoxImage.Error);
            await ExitAsync(1);
        }
    }

    private void SessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock)
            Dispatcher.BeginInvoke(() => _voice?.SetSessionLocked(e.Reason == SessionSwitchReason.SessionLock));
    }

    private static Dictionary<string, string?> Parse(string[] args)
    {
        var options = new Dictionary<string, string?>();
        for (var i = 0; i < args.Length; i++)
        {
            var name = args[i];
            var value = name switch
            {
                "--open" or "--startup" or "--migrate-desktop-agent" or "--smoke-ui" or "--smoke-management" => null,
                "--data-root" or "--source-root" when i + 1 < args.Length && !args[i + 1].StartsWith("--") => args[++i],
                "--launch-origin" when i + 1 < args.Length && args[i + 1] is "host_manual" or "direct_task" or "via_kotorintoys" => args[++i],
                _ => throw new ArgumentException("起動オプションを確認してください。")
            };
            if (!options.TryAdd(name, value)) throw new ArgumentException("起動オプションが重複しています。");
        }
        if (options.ContainsKey("--source-root") && !options.ContainsKey("--migrate-desktop-agent"))
            throw new ArgumentException("--source-root は移行時だけ使用できます。");
        return options;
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

    private async Task RunUiSmokeAsync(VoiceInputController voice, AgentPaths paths)
    {
        voice.Open();
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        var window = Windows.OfType<VoiceInputWindow>().Single();
        if (!window.IsVisible || window.FindName("TargetButton") is not Button { ActualWidth: > 0, ActualHeight: > 0 })
            throw new InvalidOperationException("音声入力ウィンドウを表示できません。");
        voice.SetSessionLocked(true);
        voice.Open();
        if (window.IsVisible) throw new InvalidOperationException("ロック中に音声入力ウィンドウが表示されました。");
        voice.SetSessionLocked(false);
        voice.Open();
        if (!window.IsVisible) throw new InvalidOperationException("ロック解除後に音声入力ウィンドウを表示できません。");
        voice.SetPaused(true);
        voice.Open();
        if (!voice.IsPaused || window.IsVisible) throw new InvalidOperationException("一時停止中に音声入力ウィンドウが表示されました。");
        voice.SetPaused(false);
        voice.Open();
        if (voice.IsPaused || !window.IsVisible) throw new InvalidOperationException("再開後に音声入力ウィンドウを表示できません。");
        var live = (FrameworkElement)window.FindName("LiveGroup");
        if (live.Visibility != Visibility.Collapsed || window.FindName("Cards") is not null)
            throw new InvalidOperationException("初期状態の確定欄と即時表示を確認できません。");
        var speech = new EchoType.Core.ExternalSpeechSettings
        {
            Mode = EchoType.Core.ExternalSpeechMode.Server,
            Endpoint = "https://speech.example.test/v1/audio/transcriptions",
            Model = "fixture-final"
        };
        voice.SaveSettings(voice.Settings with { ExternalSpeech = speech, LiveDisplayEnabled = true, LiveSpeech = speech with { Model = "fixture-live" } });
        if (live.Visibility != Visibility.Visible || !((TextBlock)window.FindName("LiveLabel")).Text.Contains("fixture-live") ||
            !((TextBlock)window.FindName("RecognitionText")).Text.Contains("fixture-final"))
            throw new InvalidOperationException("即時表示と確定のモデルが別々に表示されません。");
        var settings = new VoiceInputSettingsWindow(voice) { Owner = window, ShowActivated = false };
        settings.Show();
        settings.UpdateLayout();
        var controls = VisualChildren(settings).OfType<FrameworkElement>().ToArray();
        var viewport = controls.OfType<ScrollViewer>().Single(element =>
            System.Windows.Automation.AutomationProperties.GetAutomationId(element) == "VoiceSettingsViewport");
        var rows = controls.OfType<StackPanel>().Single(element =>
            System.Windows.Automation.AutomationProperties.GetAutomationId(element) == "RegisteredSpeechModels");
        var choices = VisualChildren(rows).OfType<RadioButton>().ToArray();
        var buttons = controls.OfType<Button>().Where(button => button.IsVisible).ToArray();
        var sizes = buttons.Select(button => (button.ActualWidth, button.ActualHeight)).Distinct().ToArray();
        RadioButton Choice(string role, string model) => choices.Single(choice => choice.GroupName == role &&
            choice.Tag is EchoType.Core.SpeechSelection selection && selection.Model == model);
        if (!settings.IsVisible || viewport.Content is not Grid { ColumnDefinitions.Count: 3 } ||
            viewport.ViewportHeight >= 450 && viewport.ScrollableHeight > 1 ||
            choices.Length != 8 || Choice("確定", "fixture-final").IsChecked != true ||
            Choice("即時表示", "fixture-live").IsChecked != true || sizes is not [(112, 32)])
            throw new InvalidOperationException($"モデル一覧・既存設定・ボタン寸法を確認できません（画面 {viewport.ViewportHeight:F1}px / 縦スクロール {viewport.ScrollableHeight:F1}px）。");
        Choice("確定", "fixture-live").IsChecked = true;
        if (Choice("確定", "fixture-final").IsChecked != false || Choice("即時表示", "fixture-live").IsChecked != true)
            throw new InvalidOperationException("同じ一覧で確定と即時表示を個別に選べません。");
        Console.WriteLine($"設定の3列・ボタン112×32・既存モデルの引継ぎと個別選択を確認 / 縦スクロール {viewport.ScrollableHeight:F1}px");
        await VerifyCloudSpeechEditorAsync(settings);
        settings.Close();
        window.Close();
        if (window.IsVisible) throw new InvalidOperationException("閉じる操作で格納できません。");
        voice.Open();
        window.WindowState = WindowState.Minimized;
        if (window.IsVisible) throw new InvalidOperationException("最小化で格納できません。");
        voice.Open();
        if (!window.IsVisible || window.WindowState == WindowState.Minimized)
            throw new InvalidOperationException("格納したウィンドウを再表示できません。");
        Console.WriteLine("設定、即時表示の切替、独立したモデル名、一時停止、閉じる・最小化・再表示を確認しました。");
    }

    private async Task VerifyCloudSpeechEditorAsync(Window owner)
    {
        foreach (var mode in new[] { EchoType.Core.ExternalSpeechMode.OpenAI, EchoType.Core.ExternalSpeechMode.Gemini })
        {
            var preset = EchoType.Core.ExternalSpeechSettings.CloudPreset(mode)!;
            var models = new List<EchoType.Core.RegisteredSpeechModel>();
            var input = Dispatcher.InvokeAsync(() =>
            {
                var editor = Windows.OfType<EntryDialog>().Single(window => window.Owner == owner);
                try
                {
                    editor.UpdateLayout();
                    var controls = VisualChildren(editor).ToArray();
                    controls.OfType<ComboBox>().Single(box => box.Items.Contains(mode.ToString())).SelectedItem = mode.ToString();
                    var key = controls.OfType<PasswordBox>().Single();
                    var guide = controls.OfType<Button>().Single(button => Equals(button.Content, "APIキーを取得"));
                    if (key.IsVisible || !guide.IsVisible ||
                        !controls.OfType<TextBox>().Any(box => box.IsReadOnly && box.Text == preset.Endpoint))
                        throw new InvalidOperationException("公式URLとAPIキー設定を表示できません。");
                    controls.OfType<Button>().Single(button => Equals(button.Content, "保存")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if (editor.IsVisible) throw new InvalidOperationException("API接続を保存できません。");
                }
                finally { if (editor.IsVisible) editor.Close(); }
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var connection = VoiceInputSettingsWindow.EditSpeechConnection(owner, null, models);
            await input.Task;
            if (connection?.Settings is not { ApiKey: "" } saved || saved.Mode != mode ||
                models.Single().Selection.Model != preset.Model)
                throw new InvalidOperationException("APIの接続設定と既定モデルを登録できません。");
        }
        Console.WriteLine("OpenAIとGeminiの公式URL、APIキーの取得案内、既定モデルの登録を確認しました。");
    }

    private static IEnumerable<DependencyObject> VisualChildren(DependencyObject parent)
    {
        for (var index = 0; index < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, index);
            yield return child;
            foreach (var descendant in VisualChildren(child)) yield return descendant;
        }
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
