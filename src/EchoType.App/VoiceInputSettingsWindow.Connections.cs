using EchoType.Core;
using EchoType.Windows;
using System.Windows.Automation;
using System.Windows.Media;

namespace EchoType.App;

public sealed partial class VoiceInputSettingsWindow
{
    private Func<VoiceInputSettings, VoiceInputSettings> AddSpeechSettings(Panel column, VoiceInputSettings settings, VoiceInputController controller)
    {
        var draft = new SpeechSettingsDraft(settings);
        var live = new CheckBox { Content = "即時表示を有効にする", IsChecked = settings.LiveDisplayEnabled, Margin = new Thickness(0, 4, 0, 6) };
        column.Children.Add(live);

        Grid Row()
        {
            var grid = new Grid { MinHeight = 28 };
            grid.ColumnDefinitions.Add(new() { Width = new GridLength(1.5, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new() { Width = new GridLength(40) });
            grid.ColumnDefinitions.Add(new() { Width = new GridLength(64) });
            return grid;
        }
        void Cell(Grid grid, int index, UIElement element)
        {
            Grid.SetColumn(element, index);
            grid.Children.Add(element);
        }
        TextBlock Caption(string text, bool header = false, bool center = false) => new()
        {
            Text = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = center ? new Thickness(0) : new Thickness(6, 0, 4, 0),
            TextAlignment = center ? TextAlignment.Center : TextAlignment.Left,
            FontWeight = header ? FontWeights.SemiBold : FontWeights.Normal, ToolTip = text
        };
        var headings = Row();
        headings.Background = Brushes.WhiteSmoke;
        Cell(headings, 0, Caption("登録済みモデル", header: true));
        Cell(headings, 1, Caption("接続名", header: true));
        Cell(headings, 2, Caption("確定", header: true, center: true));
        Cell(headings, 3, Caption("即時表示", header: true, center: true));
        column.Children.Add(headings);

        var rows = new StackPanel();
        AutomationProperties.SetAutomationId(rows, "RegisteredSpeechModels");
        var scroll = new ScrollViewer { Content = rows, MinHeight = 106, MaxHeight = 290, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        scroll.ScrollChanged += (_, _) => headings.Margin = new Thickness(1, 0,
            scroll.ComputedVerticalScrollBarVisibility == Visibility.Visible ? 1 + SystemParameters.VerticalScrollBarWidth : 1, 0);
        column.Children.Add(new Border { Child = scroll, BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1) });
        var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        column.Children.Add(actions);
        var manage = SettingsButton("接続・モデル管理");
        var checkFinal = SettingsButton("確定をテスト");
        var checkPreview = SettingsButton("即時表示をテスト");
        checkFinal.ToolTip = checkPreview.ToolTip = "無音データで接続を確認します。文字起こしを確認するには［文字起こしを試す］を使います。";
        var checkMic = SettingsButton("マイクをテスト");
        checkMic.ToolTip = "3秒間の入力レベルを、このPC内で確認します。";
        var transcribe = SettingsButton("文字起こしを試す");
        foreach (var button in new[] { manage, checkFinal, checkPreview, checkMic, transcribe }) actions.Children.Add(button);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        column.Children.Add(status);
        CancellationTokenSource? pending = null;

        void UpdateTests()
        {
            checkFinal.IsEnabled = pending is null && draft.Final is not null;
            checkPreview.IsEnabled = pending is null && draft.Preview is not null;
            checkMic.IsEnabled = manage.IsEnabled = pending is null;
            transcribe.IsEnabled = pending is null && draft.Final is not null;
            transcribe.ToolTip = draft.Final is null ? "確定モデルを選択してください。" :
                $"3秒間の試験音声を確定認識先へ送ります。{DescribeDestination(draft.Resolve(draft.Final))}";
            rows.IsEnabled = pending is null;
        }
        void AddRow(string label, string connection, SpeechSelection? selection)
        {
            var row = Row();
            if (rows.Children.Count % 2 == 1) row.Background = Brushes.WhiteSmoke;
            rows.Children.Add(row);
            Cell(row, 0, Caption(label));
            Cell(row, 1, Caption(connection));
            AddRole(2, "確定", draft.Final, value => draft.Final = value);
            AddRole(3, "即時表示", draft.Preview, value => draft.Preview = value);

            void AddRole(int index, string role, SpeechSelection? current, Action<SpeechSelection?> set)
            {
                var button = new RadioButton
                {
                    GroupName = role, Tag = selection, IsChecked = current == selection,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = string.IsNullOrEmpty(connection) ? $"{role} / {label}" : $"{role} / {label} / {connection} / {selection?.Model}"
                };
                AutomationProperties.SetName(button, $"{role} {label} {connection}".TrimEnd());
                button.Checked += (_, _) => { set(selection); status.Text = ""; UpdateTests(); };
                Cell(row, index, button);
            }
        }
        void Refresh()
        {
            rows.Children.Clear();
            foreach (var connection in draft.Connections)
                foreach (var model in draft.Models.Where(model => model.Selection.ConnectionId == connection.Id))
                    AddRow(model.Label, connection.Name, model.Selection);
            AddRow(SpeechConnection.WindowsDebug.Name, "Windows", new(SpeechConnection.WindowsDebug.Id, ""));
            AddRow("未選択", "", null);
            UpdateTests();
        }
        static string DescribeDestination(ExternalSpeechSettings speech) => speech.Mode == ExternalSpeechMode.WindowsDebug
            ? "Windows標準（このPC内）" : Uri.TryCreate(speech.Endpoint, UriKind.Absolute, out var address)
                ? $"{address.Authority} / {speech.Model}" : speech.Model;

        async Task RunTestAsync(string initialStatus, Func<CancellationToken, Task<string>> test)
        {
            if (pending is not null) return;
            using var request = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            pending = request;
            UpdateTests();
            status.Text = initialStatus;
            try
            {
                var result = await test(request.Token);
                if (pending == request) status.Text = result;
            }
            catch (OperationCanceledException) { if (pending == request) status.Text = "試験がタイムアウトしました。"; }
            catch (Exception ex) { if (pending == request) status.Text = ex.Message; }
            finally
            {
                if (pending == request) pending = null;
                UpdateTests();
            }
        }

        manage.Click += (_, _) =>
        {
            if (!EditSpeechConnections(draft.Connections, draft.Models)) return;
            draft.ReconcileSelections();
            status.Text = "";
            Refresh();
        };
        async Task CheckConnectionAsync(SpeechSelection? selection)
        {
            if (selection is null) return;
            await RunTestAsync("APIの応答を確認中…", async token =>
            {
                var speech = draft.Resolve(selection);
                var result = await ExternalSpeechRecognizer.CheckAsync(speech, token);
                return speech.Mode == ExternalSpeechMode.WindowsDebug ? result : result + "（接続確認）";
            });
        }
        checkFinal.Click += async (_, _) => await CheckConnectionAsync(draft.Final);
        checkPreview.Click += async (_, _) => await CheckConnectionAsync(draft.Preview);
        checkMic.Click += async (_, _) => await RunTestAsync("マイク確認中…", async token =>
        {
            var (device, peak, _) = await controller.CaptureSpeechTestAsync(false,
                level => { if (!token.IsCancellationRequested) status.Text = $"マイク確認中… 入力 {level:P1}"; }, token);
            return peak > .003 ? $"マイク入力あり（{device.Name}、ピーク {peak:P1}）" : $"マイク入力が弱いか無音です（{device.Name}）。";
        });
        transcribe.Click += async (_, _) =>
        {
            if (draft.Final is null) return;
            var speech = draft.Resolve(draft.Final);
            var destination = DescribeDestination(speech);
            await RunTestAsync($"3秒間話してください。送信先 {destination}", async token =>
            {
                speech.ValidateForRecognition();
                var (_, peak, sample) = await controller.CaptureSpeechTestAsync(true, _ => { }, token);
                try
                {
                    if (sample is null || peak <= .003) return "マイク入力を確認できません。マイクをテストしてください。";
                    status.Text = $"文字起こしを確認中… {destination}";
                    var result = await ExternalSpeechRecognizer.RecognizeAsync(sample.Wave, speech, token);
                    if (!result.Succeeded) return $"文字起こし失敗（{destination}）\n{result.Error}";
                    var text = result.Text.Trim();
                    if (text.Length == 0) return $"APIは応答しましたが、文字は返りませんでした（{destination}）。";
                    return $"文字起こし成功（{destination}）\n{text[..Math.Min(text.Length, 100)]}";
                }
                finally { if (sample is not null) Array.Clear(sample.Wave); }
            });
        };
        Closed += (_, _) => { pending?.Cancel(); pending = null; };
        Refresh();
        return source => draft.Apply(source, live.IsChecked == true);
    }
}
