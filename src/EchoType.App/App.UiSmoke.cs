namespace EchoType.App;

public partial class App
{
    private async Task RunUiSmokeAsync(VoiceInputController voice)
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
}
