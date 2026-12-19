using EchoType.Core;
using System.Collections.ObjectModel;
using System.Diagnostics;

namespace EchoType.App;

public sealed record VoiceInputTiming(DateTimeOffset At, string Stage, string Model, double Waiting, double Processing, string Result)
{
    public string Time => At.ToLocalTime().ToString("HH:mm:ss");
    public AiTokenUsage? Usage { get; init; }
    public string InputTokens => Usage?.InputTokens.ToString("N0") ?? "未取得";
    public string OutputTokens => Usage?.OutputTokens.ToString("N0") ?? "未取得";
}

public sealed partial class VoiceInputController
{
    public ObservableCollection<VoiceInputTiming> Timings { get; } = [];
    private VoiceInputTarget? _undoTarget;
    private bool _reediting;
    internal bool ReplaceRequested => Settings.ReplaceTargetText || _reediting;
    private void RecordTiming(string stage, string model, double waiting, double processing, string result, AiTokenUsage? usage = null)
    {
        Timings.Insert(0, new(DateTimeOffset.Now, stage, model, waiting, processing, result) { Usage = usage });
        while (Timings.Count > 200) Timings.RemoveAt(Timings.Count - 1);
    }
    private async Task<string> FormatMeasuredAsync(string text, VoiceInputSettings settings, CancellationToken ct, bool simple = false)
    {
        ModelExchange? exchange = null;
        using var capture = _formatCodex?.CaptureExchanges(value => { if (value.State != "送信中") exchange = value; });
        var watch = Stopwatch.StartNew(); string outcome = "完了";
        var window = _window;
        window?.ShowFormattingProgress(simple, true);
        try { return await _format(text, settings, ct); }
        catch (OperationCanceledException) { outcome = "中止"; throw; }
        catch (Exception ex) { outcome = ex.Message; throw; }
        finally
        {
            window?.ShowFormattingProgress(simple, false);
            RecordTiming("整形", settings.FormattingModel, 0, watch.Elapsed.TotalSeconds, outcome, exchange?.Usage);
        }
    }
    private async Task<string> InsertMeasuredAsync(VoiceInputTarget target, string text, bool replace, int caret, CancellationToken ct, string reason = "manual-confirm")
    {
        var watch = Stopwatch.StartNew(); string outcome = "完了";
        ConfigureFocusLog(target, reason);
        try
        {
            var mainKey = Settings.GetRecordingShortcut().MainKey;
            outcome = await Task.Run(() => target.InsertAsync(text, ct, replace, mainKey, replacementCaret: caret));
            if (target.WriteVerified) _undoTarget = target;
            return outcome;
        }
        catch (OperationCanceledException) { outcome = "中止"; throw; }
        catch (Exception ex) { outcome = ex.Message; throw; }
        finally { RecordTiming("入力", target.ApplicationName, 0, watch.Elapsed.TotalSeconds, outcome); }
    }
    internal void RecordEditorFocus(nint window) => VoiceInputFocusJournal.Write(_paths, Guid.NewGuid().ToString("N"), "activate-editor", "show-or-current-input", window);
    private void ConfigureFocusLog(VoiceInputTarget target, string reason)
    {
        var operation = Guid.NewGuid().ToString("N");
        target.SetFocusLog((stage, window) => VoiceInputFocusJournal.Write(_paths, operation, stage, reason, window));
    }
}
