using EchoType.Core;
using EchoType.Windows;

namespace EchoType.App;

public sealed partial class VoiceInputController
{
    private sealed class Recording(VoiceInputSession session, VoiceInputLogEntry entry, VoiceInputCapture capture,
        IVoiceInputLive live, VoiceInputSettings settings)
    {
        public VoiceInputSession Session { get; } = session;
        public VoiceInputLogEntry Entry { get; } = entry;
        public VoiceInputCapture Capture { get; } = capture;
        public IVoiceInputLive Live { get; } = live;
        public VoiceInputSettings Settings { get; } = settings;
    }

    private IVoiceInputLive CreateLive()
    {
        var speech = Settings.PreviewSpeech();
        return new VoiceInputAccurateLive((segment, ct) => ExternalSpeechRecognizer.RecognizeAsync(segment.Wave, speech, ct));
    }

    private void OnGesture(VoiceInputGesture.Change change, VoiceInputTarget.FocusStamp stamp)
    {
        if (_stopping || _sessionLocked || _paused) return;
        if (change == VoiceInputGesture.Change.Started) BeginRecording(stamp);
        else if (_capture is not null) ReleaseRecording(change == VoiceInputGesture.Change.Accepted);
    }
    private void BeginRecording(VoiceInputTarget.FocusStamp stamp)
    {
        if (!Settings.Enabled || _noAudio || _busy || _automaticSending || _testingMicrophone || _capture is not null || _window?.SettingsOpen == true || _traySettings is not null) return;
        if (stamp.Window != 0) SelectApplication(VoiceInputTarget.ApplicationForWindow(stamp.Window));
        _automaticCancellation?.Cancel();
        var keepAutomaticTarget = Settings.AutomaticInput && _automaticEntries.Count > 0;
        var session = EnsureSession();
        IVoiceInputLive? startingLive = null;
        VoiceInputCapture? startingCapture = null;
        try
        {
            Settings.Validate();
            if (_recognize is null) Settings.FinalSpeech().ValidateForRecognition();
            StopPlayback(); StopMonitor();
            _window?.ResetFormattingDiff();
            var device = ResolveDevice(); _recordingDevice = device.Name;
            var noPreview = !Settings.LiveDisplayEnabled;
            var live = startingLive = noPreview ? new NoPreview() : _liveFactory();
            var capture = startingCapture = new VoiceInputCapture(_openInput(device), Settings.MaximumSeconds);
            var entry = new VoiceInputLogEntry { Number = ++session.RecordingSequence, LiveEngine = noPreview ? "" : Settings.PreviewSpeech().Model }; session.Entries.Add(entry);
            var effective = Effective(Settings);
            var recording = new Recording(session, entry, capture, live, effective with
            {
                Recognition = effective.Recognition with { DeviceNumber = device.Number, DeviceName = device.Name }
            });
            _recording = recording;
            _capture = capture;
            _previewRecordings.Add(recording);
            RegisterAutomaticRecording(recording);
            startingLive = null; startingCapture = null;
            SubscribeRecording(recording);
            capture.Start();
            _meterTimer.Start();
            var captureTarget = stamp.Window != 0 && !keepAutomaticTarget;
            if (captureTarget) _target = null;
            OpenForRecording(stamp);
            _window?.ResetLive();
            _window?.ShowRecognition("録音中");
            RefreshState(); SayRecording(entry);
            if (Settings.RecordingFeedbackSound) System.Media.SystemSounds.Asterisk.Play();
            if (captureTarget) Track(CaptureTargetAndShowAsync(recording, stamp));
        }
        catch (Exception ex)
        {
            startingCapture?.Dispose(); startingLive?.Dispose();
            if (_recording is not null) ReleaseRecording(false);
            OpenForRecording(stamp); Say(ex.Message);
            _window?.ShowRecognition(ex.Message, error: true);
        }
    }

    private void SubscribeRecording(Recording recording)
    {
        var capture = recording.Capture;
        var live = recording.Live;
        var session = recording.Session;
        var entry = recording.Entry;
        capture.Frame += live.Feed;
        live.Updated += text => _dispatcher.BeginInvoke(() =>
        {
            if (!Current(session) || !ReferenceEquals(_recording, recording)) return;
            entry.LiveText = text; entry.Changed(); _window?.ShowLive(text);
        });
        if (live is VoiceInputAccurateLive preview) preview.Failed += error => _dispatcher.BeginInvoke(() =>
        {
            if (Current(session) && ReferenceEquals(_recording, recording)) _window?.ShowLiveError(error);
        });
        capture.LimitReached += () => _dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(_recording, recording)) return;
            _keyboard?.Reset();
            ReleaseRecording(true);
        });
        capture.Interrupted += () => _dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(_recording, recording)) return;
            ReleaseRecording(false);
            Say("マイク停止により今回の録音を破棄しました。");
        });
    }

    private void OpenForRecording(VoiceInputTarget.FocusStamp stamp)
    {
        // 編集可能な入力欄がなくても、録音キーを押した窓へは戻せるようにする。
        if (stamp.Window != 0 && VoiceInputTarget.ForegroundWindow == stamp.Window)
            _recordingOrigin = stamp;
        Open();
    }
    private void SayRecording(VoiceInputLogEntry entry)
    {
        if (_window is { IsCompactDisplay: true } window) window.SetStatus("");
        else Say($"録音 #{entry.Number} … 録音キーを離すと全文認識。認識中も次の録音を開始できます。");
    }
    private void ReleaseRecording(bool keep)
    {
        var recording = _recording; if (recording is null) return;
        _recording = null; _capture = null;
        recording.Entry.Status = keep ? "音声確定中" : "破棄中"; recording.Entry.Changed();
        _window?.ShowRecognition(keep ? "文字起こし待ち" : "録音を中止しました");
        _window?.ShowLive(recording.Entry.LiveText);
        // StopAsyncは最初のawaitまでに入力受付を止める。次の録音は別のIWaveInで受け付ける。
        Track(FinishRecordingAsync(recording, keep)); RefreshState();
    }
    private async Task FinishRecordingAsync(Recording recording, bool keep)
    {
        var session = recording.Session; var entry = recording.Entry; SpeechSegment? segment = null;
        var queued = false;
        try
        {
            segment = await recording.Capture.StopAsync(keep);
            recording.Capture.Dispose();
            if (!Current(session)) return;
            VisibilityChanged();
            if (segment is null)
            {
                entry.Discarded = entry.DraftHandled = true; entry.Status = "短押し・中止で破棄";
                _automaticEntries.Discard(entry);
                if (_capture is null && ReferenceEquals(session.Entries.LastOrDefault(), entry) && _window is { IsVisible: true } window)
                {
                    Say(keep ? "マイクから音声を取得できませんでした。" : "録音を破棄しました。1秒以上押して話してください。");
                    window.KeepFeedbackVisible(() => MaybeCloseEmpty(session));
                }
                return;
            }
            entry.Seconds = segment.Seconds;
            var recognitionSettings = recording.Settings;
            var metadata = segment with { Wave = [] };
            entry.Metadata = metadata;
            entry.RecognitionSettings = recognitionSettings;
            entry.CachePath = session.Cache.Save(entry.Number, segment.Wave);
            entry.Status = "認識待ち"; entry.Changed();
            Track(RecognizeQueuedAsync(session, entry, metadata, recognitionSettings));
            queued = true;
            var live = await recording.Live.CompleteAsync(session.Cancellation.Token);
            if (!Current(session)) return;
            entry.LiveText = live.Text; entry.LiveError = live.Error;
            if (_recording is null && ReferenceEquals(session.Entries.LastOrDefault(), entry))
            {
                _window?.ShowLive(live.Text);
                if (live.Error.Length > 0) _window?.ShowLiveError(live.Error);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (Current(session)) { entry.LiveError = ex.Message; entry.Status = "失敗: " + ex.Message; Say(ex.Message); } }
        finally
        {
            if (segment is not null) Array.Clear(segment.Wave);
            recording.Capture.Dispose(); recording.Live.Dispose(); await recording.Live.Stopped; entry.LiveFinished = true;
            _previewRecordings.Remove(recording);
            if (Current(session))
            {
                if (!queued) entry.Finished = true;
                ApplyFinalResults(session);
                entry.Changed(); RefreshState(); VisibilityChanged(); MaybeCloseEmpty(session);
                TryAutomaticInput();
            }
        }
    }
}
