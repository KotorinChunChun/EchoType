namespace EchoType.App;

public sealed partial class VoiceInputController
{
    public async Task FormatAsync(bool simple = false)
    {
        if (_busy || _capture is not null || _stopping || _window is null || string.IsNullOrWhiteSpace(_window.DraftText)) return;
        var text = _window.DraftText;
        var settings = Settings with { FormattingModel = _window.SelectedFormattingModel, FormattingEffort = _window.SelectedFormattingEffort };
        try { PersistSettings(settings); }
        catch (Exception ex) { Say(ex.Message); return; }
        SetBusy(true); var operation = new CancellationTokenSource(); _operation = operation; _work = FormatCoreAsync(); await _work;
        async Task FormatCoreAsync()
        {
            var succeeded = false;
            try
            {
                Say($"{settings.FormattingModel} / {settings.FormattingEffort} で{(simple ? "単純整形" : "プロンプト用整形")}中…");
                var effective = Effective(settings);
                var formatted = await FormatMeasuredAsync(text, simple ? effective with { FormattingPrompt = settings.SimpleFormattingPrompt } : effective, operation.Token, simple); operation.Token.ThrowIfCancellationRequested();
                ValidateFormattedText(formatted, automatic: false);
                _window.ShowFormattingDiff(text, formatted); succeeded = true;
                Say(Settings.AutomaticInput && AutomaticConfirmEnabled ? "整形しました。入力へ進みます。" : "整形しました。右側を編集し、決定で入力できます。");
            }
            catch (OperationCanceledException) { Say("整形を中止しました。編集本文は保持しています。"); }
            catch (Exception ex) { Say(ex.Message); }
            finally { operation.Dispose(); _operation = null; SetBusy(false); if (succeeded) ContinueAutomaticDraft(); TryAutomaticInput(); }
        }
    }
    public async Task ConfirmAsync()
    {
        if (_busy || _capture is not null || _stopping || _window is null || (!ReplaceRequested && string.IsNullOrWhiteSpace(_window.DraftText))) return;
        if (_target is null) { Say("ターゲットをドラッグして入力先を指定してください。"); return; }
        if (ReplaceRequested && !ReplacementReady) { Say("入力先の本文を取得してから決定してください。"); return; }
        var target = _target; var text = _window.DraftText;
        if (!target.CanReturnFocus)
        {
            Say("別のアプリへ移動したため入力を停止しました。入力先を確認して決定してください。");
            return;
        }
        var session = EnsureSession();
        var replace = ReplaceRequested;
        var caret = _window.DraftCaretIndex;
        SetBusy(true); var operation = new CancellationTokenSource(); _operation = operation; _work = SendAsync(); await _work;
        async Task SendAsync()
        {
            try
            {
                var result = await InsertMeasuredAsync(target, text, replace, caret, operation.Token);
                if (!Current(session)) return;
                Say(result);
                if (target.WriteVerified)
                {
                    ClearInputTarget();
                    _window.DraftText = ""; Dismiss();
                }
            }
            catch (OperationCanceledException) { if (Current(session)) Say("入力を中止しました。"); }
            catch (Exception ex) { if (Current(session)) Say(InputFailure(target, ex.Message)); }
            finally
            {
                ReleaseConsumedTarget(target);
                operation.Dispose(); _operation = null; SetBusy(false);
                if (Current(session) && _window.IsVisible && target.CanReturnFocus) _window.FocusDraft();
            }
        }
    }

    private static void ValidateFormattedText(string formatted, bool automatic)
    {
        if (!string.IsNullOrWhiteSpace(formatted) && formatted.Length <= 16000) return;
        const string message = "整形結果が空、または16000文字を超えています。";
        throw new InvalidOperationException(automatic ? message : message + "元の本文を保持しました。");
    }

    private static string InputFailure(VoiceInputTarget? target, string message) =>
        target?.Consumed == true ? "入力結果が不明です。自動再送はしません。入力先を確認してください。" : message;

    private void ReleaseConsumedTarget(VoiceInputTarget? target)
    {
        if (target?.Consumed == true && ReferenceEquals(_target, target)) ClearInputTarget();
    }

    private void ClearInputTarget()
    {
        _target = null;
        _loadedTarget = null;
        _window?.ShowTarget(null);
    }

    public async Task UndoLastInputAsync(bool edit)
    {
        if (ConfigurationLocked || _stopping) { Say("処理完了後に戻してください。"); return; }
        if (_undoTarget is not { } previous) { Say("戻せる入力がありません。"); return; }
        if (_loadingTarget || (!string.IsNullOrEmpty(_window?.DraftText) && (_loadedTarget is null || _window.DraftText != _loadedTarget.OriginalText)) || (_session?.Entries.Count ?? 0) > 0) { Say("現在の候補と編集を完了してから戻してください。"); return; }
        SetBusy(true);
        try
        {
            ConfigureFocusLog(previous, "explicit-undo");
            var mainKey = Settings.GetRecordingShortcut().MainKey;
            var target = await Task.Run(() => previous.UndoAsync(mainKey: mainKey)); _undoTarget = null;
            ++_targetLoadVersion; ++_targetCaptureVersion;
            _target = target; _lastExternal = target;
            if (edit)
            {
                _reediting = true; _loadedTarget = target; Open();
                _window!.ShowReedit(previous.VerifiedText!); _window.ShowTarget(target);
                Say("入力を戻しました。本文を編集して決定してください。");
            }
            else { _reediting = false; _loadedTarget = null; if (_window is not null) { _window.DraftText = ""; _window.ResetFormattingDiff(); _window.ShowTarget(target); } Say("直前の入力を戻しました。"); }
        }
        catch (Exception ex) { Say("戻せません: " + ex.Message); }
        finally { SetBusy(false); }
    }
}
