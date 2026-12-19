using EchoType.Core;
using EchoType.Windows;

namespace EchoType.App;

public sealed partial class VoiceInputController
{
    private async Task RecognizeQueuedAsync(VoiceInputSession session, VoiceInputLogEntry entry, SpeechSegment metadata, VoiceInputSettings settings)
    {
        var token = session.Cancellation.Token;
        var speech = settings.FinalSpeech();
        var waiting = System.Diagnostics.Stopwatch.StartNew();
        var watch = new System.Diagnostics.Stopwatch();
        AsrResult result;
        try
        {
            await _recognitionSlots.WaitAsync(token);
            try
            {
                waiting.Stop();
                watch.Start();
                if (!Current(session)) return;
                entry.Status = "確定認識中"; entry.Changed();
                _window?.ShowRecognition($"認識中  {speech.Model}");
                result = await Task.Run(async () =>
                {
                    var wave = session.Cache.Read(entry.CachePath);
                    try
                    {
                        if (_recognize is not null) return await _recognize(AsrEngines.ExternalTranscription, metadata with { Wave = wave }, settings.Recognition, token);
                        return await ExternalSpeechRecognizer.RecognizeAsync(wave, speech, token);
                    }
                    finally { Array.Clear(wave); }
                }, token);
            }
            finally { _recognitionSlots.Release(); }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception ex) { result = new(AsrEngines.ExternalTranscription, "", watch.Elapsed.TotalSeconds, ex.Message); }
        if (!Current(session) || token.IsCancellationRequested) return;
        result = result with { PendingSeconds = result.PendingSeconds + waiting.Elapsed.TotalSeconds };
        if (result.Succeeded && string.IsNullOrWhiteSpace(result.Text))
            result = result with { Error = "音声から文字を認識できませんでした。" };
        // 録音順と完了順が違っても、表示されたエラーから同じ試行へ移動できるようにする。
        if (!result.Succeeded) entry.FailureOrder = ++session.FailureSequence;
        entry.Results = [result];
        entry.Finished = true;
        entry.Status = result.Succeeded ? "認識完了" : "認識失敗";
        entry.Changed(); RefreshState();
        RecordTiming($"録音 #{entry.Number}", speech.Model, result.PendingSeconds + result.QueueSeconds,
            result.RecognitionSeconds ?? result.ProcessingSeconds, result.Succeeded ? "完了" : result.Error);
        _window?.ShowRecognition(result.Succeeded ? $"認識完了  {speech.Model}" : $"認識失敗  {speech.Model}  {result.Error}", !result.Succeeded);
        if (!result.Succeeded) Say("確定認識: " + result.Error);
        ApplyFinalResults(session);
        MaybeCloseEmpty(session);
    }

    private void ApplyFinalResults(VoiceInputSession session)
    {
        if (!Current(session) || _busy || _capture is not null || _window?.IsVisible != true) return;
        if (Settings.AutomaticInput) { TryAutomaticInput(); return; }
        foreach (var entry in session.Entries.TakeWhile(entry => entry.Finished).Where(entry => !entry.DraftHandled))
        {
            if (entry.Results.FirstOrDefault() is { Succeeded: true } result)
            {
                if (!_window.InsertDraft(Settings.CompleteCandidate(result.Text), focus: false)) break;
                _window.ResetFormattingDiff();
            }
            entry.DraftHandled = true;
        }
        _window.ShowDraftProgress(DraftProgress.From(session.Entries));
    }

    public async Task RetryRecognitionAsync(VoiceInputLogEntry entry)
    {
        var session = _session;
        if (ConfigurationLocked || session is null || !session.Entries.Contains(entry)) return;
        // 元の失敗行を選び直しても、同じ録音の最新の試行を使い、採用済みの音声を繰り返さない。
        entry = session.Entries.Last(item => item.RecordingNumber == entry.RecordingNumber);
        if (!entry.Finished || entry.Metadata is null || entry.RecognitionSettings is null) return;
        if (entry.RecognitionSettings.FinalSpeech() != Settings.FinalSpeech())
        {
            Say("認識先が変わりました。現在の認識先で使う場合は録音し直してください。");
            return;
        }
        if (entry.Results.FirstOrDefault() is not { Succeeded: false }) { Say("失敗した認識はありません。"); return; }
        try
        {
            var wave = session.Cache.Read(entry.CachePath);
            var retry = new VoiceInputLogEntry { Number = ++session.RecordingSequence, RetrySourceNumber = entry.RecordingNumber,
                LiveEngine = "", LiveFinished = true, Status = $"#{entry.Number} を再試行", Seconds = entry.Seconds,
                Metadata = entry.Metadata, RecognitionSettings = entry.RecognitionSettings };
            try { retry.CachePath = session.Cache.Save(retry.Number, wave); } finally { Array.Clear(wave); }
            session.Entries.Add(retry); RefreshState();
            if (Settings.AutomaticInput)
            {
                _automaticSession = session; _automaticFaulted = false;
                _automaticEntries.Retry(entry, retry);
            }
            await RecognizeQueuedAsync(session, retry, retry.Metadata, retry.RecognitionSettings);
        }
        catch (Exception ex) { Say("再試行できません: " + ex.Message); }
    }
}
