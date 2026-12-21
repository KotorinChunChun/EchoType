Console.OutputEncoding = new System.Text.UTF8Encoding(false);
if (args is ["--voice-focus-native-fixture"]) return VoiceInputNativeFocusDiagnostics.Fixture();
if (args is ["--isolated", var mode]) return IsolatedDesktopDiagnostics.Run(mode);
if (args is ["--isolated-app", var app]) return IsolatedDesktopDiagnostics.Run("app", app);
if (args is ["--isolated-app-legacy-settings", var legacyApp]) return IsolatedDesktopDiagnostics.Run("app-legacy", legacyApp);
if (args is ["--isolated-management", var managementApp]) return IsolatedDesktopDiagnostics.Run("management", managementApp);
if (args is ["--management-timeout-child"]) { await Task.Delay(60000); return 1; }
if (args is ["--queue-child"]) return VoiceInputQueueDiagnostics.Run();
if (args is ["--focus-child"]) return VoiceInputMonitorDiagnostics.Run(20);
if (args is ["--focus-interactive"]) return VoiceInputMonitorDiagnostics.Run(1, interactive: true);
if (args is ["--confirm-interactive"]) return VoiceInputMonitorDiagnostics.Run(0, interactive: true, confirmOnly: true);
if (args is ["--speech-loopback", var endpoint]) return await ExternalSpeechTests.LoopbackAsync(endpoint);
if (args is ["--windows-speech-smoke", var windowsWave])
    return await ExternalSpeechTests.WindowsSpeechAsync(windowsWave);
if (args is ["--transcription-server-smoke", var url, var model, var wave])
{
    var settings = new EchoType.Core.ExternalSpeechSettings { Mode = EchoType.Core.ExternalSpeechMode.TranscriptionServer, Endpoint = url, Model = model };
    var target = settings.ValidateEndpoint();
    if (!System.Text.RegularExpressions.Regex.IsMatch(model, @"^[a-zA-Z0-9_.\-/]+$"))
        throw new ArgumentException("試験にはサーバーのモデルIDを指定してください。");
    return IsolatedDesktopDiagnostics.Run("server-voice", serverArguments: [target.AbsoluteUri, model, Path.GetFullPath(wave)]);
}
if (args is ["--transcription-server-child", var childUrl, var childModel, var childWave])
    return VoiceInputQueueDiagnostics.Run(childUrl, childModel, childWave);
if (args.Length != 0) return 2;

var root = Path.Combine(AppContext.BaseDirectory, "test-output", Guid.NewGuid().ToString("N"));
var tests = new List<(string Name, Func<Task> Test)>();
VoiceInputTests.Add(tests, root);
tests.Add(("外部認識の選択・保存と要求形式、APIキーと失敗メッセージを確認", () => ExternalSpeechTests.RunAsync(root)));
tests.Add(("GeminiとOpenAIの文字起こし、認証、送信先及び設定復元を確認", () => ExternalSpeechTests.CloudProvidersAsync(root)));
tests.Add(("外部認識のJSON不正・本文欠落・利用者の中止を区別する", ExternalSpeechTests.ResponseFailuresAsync));
tests.Add(("接続編集中は元の設定を保ち、削除したモデルだけ選択を解除する", ExternalSpeechTests.EditSelectionsAsync));
tests.Add(("自動入力は未完了・失敗を追い越さず、再試行の順番と未採用の本文を保つ", AutomaticDraftQueueTests.Run));
tests.Add(("起動引数の既定値、管理起動、隔離、移行の制約を確認する", StartupOptionsTests.Run));
tests.Add(("失敗の完了順・再試行・破棄を区別し、未解決の録音だけに案内する", DraftProgressTests.Run));
MigrationTests.Add(tests, root);
var failures = 0;
foreach (var (name, test) in tests)
{
    try { await test(); Console.WriteLine("成功: " + name); }
    catch (Exception ex) { failures++; Console.Error.WriteLine("失敗: " + name + " — " + ex.Message); }
}
Console.WriteLine($"{tests.Count - failures}/{tests.Count}件成功");
return failures == 0 ? 0 : 1;
