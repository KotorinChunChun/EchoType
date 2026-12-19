using EchoType.Core;
using EchoType.Windows;
using NAudio.Wave;
using System.Windows.Threading;

namespace EchoType.App;

public sealed partial class VoiceInputController
{
    private readonly AgentPaths _paths;
    private readonly SecureStore _store;
    private readonly SemaphoreSlim _recognitionSlots = new(2, 2);
    private readonly Dispatcher _dispatcher;
    private readonly bool _noAudio;
    private readonly bool _monitorTargets;
    private readonly Func<VoiceInputTarget.FocusStamp> _readTargetFocus;
    private readonly Func<VoiceInputTarget.FocusStamp, VoiceInputTarget> _captureOpenTarget;
    private readonly Func<string, VoiceInputSettings, CancellationToken, Task<string>> _format;
    private readonly CodexClient? _formatCodex;
    private readonly Func<InputDevice, IWaveIn> _openInput;
    private readonly Func<string, SpeechSegment, AppSettings, CancellationToken, Task<AsrResult>>? _recognize;
    private readonly Func<IVoiceInputLive> _liveFactory;
    private readonly VoiceInputKeyboard? _keyboard;
    private readonly DispatcherTimer _targetTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _meterTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly HashSet<Task> _tasks = [];
    private readonly List<CancellationTokenSource> _retired = [];
    private InputDevice? _explicitDevice;
    private string _recordingDevice = "";
    private VoiceInputWindow? _window;
    private VoiceInputSettingsWindow? _traySettings;
    private VoiceInputTarget? _target, _lastExternal, _placedTarget;
    private VoiceInputTarget? _loadedTarget;
    private int _targetCaptureVersion;
    private int _targetLoadVersion;
    private bool _loadingTarget;
    public bool ReplacementReady => _target is not null && ReferenceEquals(_loadedTarget, _target);
    private string _targetError = "入力欄で設定した録音キーを押すか、ターゲットをドラッグしてください。";
    private VoiceInputCapture? _capture, _inputMonitor;
    private Recording? _recording;
    private VoiceInputSession? _session;
    private CancellationTokenSource? _operation;
    private Task _work = Task.CompletedTask;
    private VoiceInputTarget.FocusStamp _lastExternalFocus;
    private VoiceInputTarget.FocusStamp _recordingOrigin;
    private bool _busy, _stopping, _sessionLocked;
    private WaveOutEvent? _playback;
    private WaveFileReader? _playReader;
    private byte[]? _playWave;
    private readonly HashSet<Recording> _previewRecordings = [];
    public VoiceInputSettings Settings { get; private set; }
    public event Action<string>? Status;
    private bool ConfigurationLocked => _busy || _capture is not null || (_session?.Pending ?? 0) > 0;
    public VoiceInputController(AgentPaths paths, SecureStore store, Dispatcher dispatcher, bool noAudio, bool monitor,
        Func<string, VoiceInputSettings, CancellationToken, Task<string>>? formatter = null,
        Func<InputDevice, IWaveIn>? openInput = null,
        Func<string, SpeechSegment, AppSettings, CancellationToken, Task<AsrResult>>? recognizer = null,
        Func<int, bool>? keyState = null, Func<IVoiceInputLive>? liveFactory = null,
        Func<VoiceInputTarget.FocusStamp>? readTargetFocus = null,
        Func<VoiceInputTarget.FocusStamp, VoiceInputTarget>? captureOpenTarget = null)
    {
        _paths = paths; _store = store; _dispatcher = dispatcher; _noAudio = noAudio;
        _monitorTargets = monitor; _readTargetFocus = readTargetFocus ?? VoiceInputTarget.CaptureFocusStamp;
        _captureOpenTarget = captureOpenTarget ?? VoiceInputTarget.CaptureRemembered;
        Settings = store.LoadVoiceInputSettings();
        _commonSettings = Settings; _profiles = store.GetVoiceProfiles(); _words = store.GetPersonalWords();
        _formatCodex = formatter is null ? new CodexClient(paths) : null;
        _format = formatter ?? _formatCodex!.FormatVoiceInputAsync;
        _openInput = openInput ?? (device => device.Open());
        _recognize = recognizer; _liveFactory = liveFactory ?? CreateLive;
        _meterTimer.Tick += (_, _) => UpdateMeter();
        if (monitor)
        {
            _keyboard = new(Settings.GetRecordingShortcut(), keyState);
            _keyboard.Changed += (change, stamp) =>
            {
                var generation = Volatile.Read(ref _pauseGeneration);
                _dispatcher.BeginInvoke(() =>
                {
                    if (generation == _pauseGeneration) OnGesture(change, stamp);
                });
            };
            _keyboard.EscapePressed += () =>
            {
                // 本体・設定画面にフォーカスがあるときはWPF側で処理し、二重に閉じない。
                if (!VoiceInputTarget.ExternalForeground) return;
                var generation = Volatile.Read(ref _pauseGeneration);
                _dispatcher.BeginInvoke(() =>
                {
                    if (generation != _pauseGeneration || _paused || _sessionLocked || _stopping) return;
                    if (_window?.SettingsOpen == true) _window.CloseSettings();
                    else if (_window?.IsVisible == true || _capture is not null || _busy) Dismiss();
                });
            };
            _targetTimer.Tick += (_, _) => { if (!ConfigurationLocked) TrackTarget(); };
            _targetTimer.Start(); TrackTarget();
        }
    }
    private VoiceInputSession EnsureSession()
    {
        if (_session is null)
        {
            _session = new(_paths); _window?.BindLog(_session.Entries);
        }
        return _session;
    }
    private bool Current(VoiceInputSession session) => !_stopping && !session.Closed && ReferenceEquals(_session, session);
    public void Open()
    {
        if (_stopping || _sessionLocked || _paused) return;
        if (_window?.IsVisible != true && _capture is null)
            _recordingOrigin = VoiceInputTarget.CaptureFocusStamp();
        if (_capture is null) SelectApplication((_target ?? _lastExternal)?.ApplicationPath ?? "");
        TrackTarget();
        var session = EnsureSession();
        _window ??= new(this, Settings); _window.BindLog(session.Entries);
        if (!_window.IsVisible) TemporarilyPinned = false;
        if (_capture is null && _target is null) _target = _lastExternal;
        _window.ShowTarget(_target, _targetError); RefreshState();
        var wasVisible = _window.IsVisible;
        if (!wasVisible) _window.ResetFormattingDiff();
        if (!wasVisible && Settings.ReplaceTargetText && !_reediting) _loadedTarget = null;
        _window.SetOverlayActivation(true); _window.Show();
        if (ReplaceRequested && _target is not null && !ReplacementReady) Track(LoadTargetTextAsync(_target));
        if (!wasVisible || !ReferenceEquals(_placedTarget, _target)) { _placedTarget = _target; Track(_window.PlaceNearTargetAsync(_target)); }
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        VisibilityChanged(); UpdateMeter();
        ApplyFinalResults(session);
        if (_capture is null && _target is null && _lastExternalFocus.Window != 0 && _monitorTargets)
            Track(CaptureTargetForOpenAsync(session, _lastExternalFocus, ++_targetCaptureVersion));
    }
    public void OpenSettings()
    {
        if (_stopping || _sessionLocked || ConfigurationLocked || _window?.SettingsOpen == true || _traySettings is not null) return;
        var dialog = _traySettings = new VoiceInputSettingsWindow(this);
        if (_window?.IsVisible == true) dialog.Owner = _window;
        else dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        try { if (dialog.ShowDialog() == true) _window?.ShowProfileSettings(Settings); }
        finally { _traySettings = null; }
    }
    public void SaveSettings(VoiceInputSettings settings)
    {
        if (ConfigurationLocked) throw new InvalidOperationException("録音・認識の終了後に設定を保存してください。");
        var shortcut = settings.GetRecordingShortcut();
        var keysChanged = shortcut != Settings.GetRecordingShortcut();
        PersistSettings(settings);
        _window?.ShowProfileSettings(Settings);
        Say("音声入力の設定を保存しました。");
        if (keysChanged) _keyboard?.Configure(shortcut);
    }
    public void SelectDevice(InputDevice device)
    {
        if (_capture is not null || _busy || _stopping) throw new InvalidOperationException("録音・整形終了後にデバイスを選択してください。");
        var settings = Settings with { Recognition = Settings.Recognition with { DeviceNumber = device.Number, DeviceName = device.Name } };
        PersistSettings(settings); _explicitDevice = device;
        Say("録音デバイスを保存しました。次の押下音声から使用します。"); StopMonitor(); VisibilityChanged();
    }
    public void ForgetDeviceSelection() { _explicitDevice = null; StopMonitor(); VisibilityChanged(); }
    private InputDevice ResolveDevice() => InputDevice.Resolve(RecordingDevices.InputDevices(), Settings.Recognition.DeviceNumber, Settings.Recognition.DeviceName,
        _explicitDevice == new InputDevice(Settings.Recognition.DeviceNumber, Settings.Recognition.DeviceName));
    public void VisibilityChanged()
    {
        if (_stopping || _paused || _noAudio || _window?.IsVisible != true) { StopMonitor(); return; }
        if (_capture is not null || _inputMonitor is not null || _testingMicrophone) return;
        try
        {
            var device = ResolveDevice(); _recordingDevice = device.Name;
            var monitor = new VoiceInputCapture(_openInput(device), 2, monitorOnly: true); _inputMonitor = monitor;
            monitor.Interrupted += () => _dispatcher.BeginInvoke(() =>
            {
                if (!ReferenceEquals(_inputMonitor, monitor)) return;
                StopMonitor(); UpdateMeter(); Say("マイクが停止しました。デバイスを選び直してください。");
            });
            monitor.Start(); _meterTimer.Start();
        }
        catch (Exception ex) { StopMonitor(); Say("マイクを開けません: " + ex.Message); }
    }
    private void StopMonitor()
    {
        var monitor = _inputMonitor; _inputMonitor = null; monitor?.Dispose();
        if (_capture is null) _meterTimer.Stop();
    }
    private void UpdateMeter()
    {
        if (_window?.IsVisible == true) _window.ShowMeter(_capture?.Meter() ?? _inputMonitor?.Meter(), _recordingDevice, _capture is not null);
    }
    private void Say(string message) { _window?.SetStatus(message); Status?.Invoke("音声入力: " + message); }
    private void RefreshState()
    {
        var automaticPending = Settings.AutomaticInput && (_automaticEntries.Count > 0 || _automaticDraftRequested) && !_automaticFaulted;
        _window?.ShowDraftProgress(_session is null ? default : DraftProgress.From(_session.Entries));
        _window?.SetActivity(_capture is not null, _session?.Pending ?? 0,
            _busy || _loadingTarget || _automaticProcessing || automaticPending);
    }
    private void SetBusy(bool busy) { _busy = busy; RefreshState(); if (!busy && _session is { } session) ApplyFinalResults(session); }
    private void Track(Task task)
    {
        _tasks.Add(task); _ = Observe();
        async Task Observe() { try { await task; } catch (Exception ex) { if (!_stopping) Say(ex.Message); } finally { _tasks.Remove(task); } }
    }
    private void MaybeCloseEmpty(VoiceInputSession session)
    {
        if (TemporarilyPinned || _window?.IsFeedbackVisible == true || !Current(session) || _capture is not null || session.Entries.Any(e => !e.Finished || !e.LiveFinished)) return;
        if (session.Entries.Any(e => e.LiveText.Length > 0 || e.LiveError.Length > 0 || e.Results.Any(r => r.Text.Length > 0 || r.Error is { Length: > 0 }))) return;
        if (!string.IsNullOrWhiteSpace(_window?.DraftText)) return;
        Dismiss();
    }
    public void Play(VoiceInputLogEntry entry)
    {
        if (_capture is not null) { Say("録音終了後に再生してください。"); return; }
        try
        {
            StopPlayback();
            if (_session is null || !_session.Entries.Contains(entry)) return;
            _playWave = _session.Cache.Read(entry.CachePath);
            _playReader = new WaveFileReader(new MemoryStream(_playWave, false)); _playback = new(); _playback.Init(_playReader); _playback.Play();
        }
        catch (Exception ex) { StopPlayback(); Say(ex.Message); }
    }
    public void StopPlayback()
    {
        _playback?.Stop(); _playback?.Dispose(); _playback = null; _playReader?.Dispose(); _playReader = null;
        if (_playWave is not null) Array.Clear(_playWave); _playWave = null;
    }
    public void SetCapturePanelExpanded(bool expanded)
    {
        var settings = Settings with { CapturePanelExpanded = expanded };
        PersistSettings(settings);
    }
    public void SaveWindowSize(double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width < 240 || height < 180 || width > 16000 || height > 16000) return;
        if (Settings.WindowWidth == width && Settings.WindowHeight == height) return;
        var settings = Settings with { WindowWidth = width, WindowHeight = height };
        PersistSettings(settings);
    }
    public void Cancel() => Dismiss();
    internal void HideToTray()
    {
        ++_targetCaptureVersion;
        _automaticTargetPending = false;
        HideInputWindow();
        VisibilityChanged();
    }
    private void HideInputWindow()
    {
        var origin = _recordingOrigin;
        _recordingOrigin = default;
        if (_window is not { IsVisible: true } window) return;
        // 前面化できるうちに戻す。すでに他の窓が前面にある場合は、そのフォーカスを保持する。
        if (!_stopping && !_paused && !_sessionLocked)
            VoiceInputTarget.RestoreRecordingFocus(origin, new System.Windows.Interop.WindowInteropHelper(window).Handle);
        window.Hide();
    }
    internal void SetSessionLocked(bool locked)
    {
        _sessionLocked = locked;
        _keyboard?.Reset();
        if (!locked) return;
        _window?.CloseSettings();
        _traySettings?.Close();
        Dismiss();
        _lastExternal = null;
        _lastExternalFocus = default;
    }

    public void Dismiss()
    {
        RememberUnsentDraft();
        _reediting = false;
        ++_targetCaptureVersion; ++_targetLoadVersion;
        _loadingTarget = false; _automaticTargetPending = false;
        ResetAutomaticInput();
        _keyboard?.Reset(); _operation?.Cancel();
        var session = _session; _session = null;
        if (session is not null) { session.Closed = true; session.Cancellation.Cancel(); _retired.Add(session.Cancellation); }
        HideInputWindow(); StopMonitor(); StopPlayback(); ReleaseRecording(false);
        if (session is not null)
        {
            try { session.Cache.Dispose(); } catch (Exception ex) { Say("一時音声の削除に失敗しました: " + ex.Message); }
        }
        _window?.BindLog(null); _window?.ShowLive("");
        _target = null; _loadedTarget = null; _placedTarget = null;
        if (_lastExternal?.Consumed == true) _lastExternal = null;
        _window?.ResetSession(); RefreshState();
    }
    public async Task StopAsync()
    {
        _stopping = true; _targetTimer.Stop(); _meterTimer.Stop(); _keyboard?.Dispose(); Dismiss(); await _work;
        while (_tasks.Count > 0)
        {
            await Task.WhenAll(_tasks.ToArray());
            // 完了TaskのObserve継続がまだDispatcher待ちでも、同期ループで占有しない。
            await Task.Yield();
        }
        foreach (var cancellation in _retired) cancellation.Dispose();
        _recognitionSlots.Dispose(); _window?.CloseForExit();
    }
}
