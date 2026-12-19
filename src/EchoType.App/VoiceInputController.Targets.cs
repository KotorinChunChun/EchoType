namespace EchoType.App;

public sealed partial class VoiceInputController
{
    private void TrackTarget()
    {
        if (_stopping || _sessionLocked || _paused || !_monitorTargets) return;
        // 監視中はUIA・本文・選択範囲に触れない。外部プロバイダーへの遅延要求を残さない。
        var stamp = _readTargetFocus();
        if (stamp.Window == 0) return;
        if (_recordingOrigin.Window != stamp.Window) _recordingOrigin = default;
        if (stamp.Window != _lastExternalFocus.Window || stamp.Focus != _lastExternalFocus.Focus || stamp.ProcessId != _lastExternalFocus.ProcessId)
        {
            _lastExternal = null;
            VoiceInputFocusJournal.Write(_paths, "", "observe", "native-focus-changed", stamp.Focus);
        }
        _lastExternalFocus = stamp;
    }
    private async Task CaptureTargetForOpenAsync(VoiceInputSession session, VoiceInputTarget.FocusStamp stamp, int version)
    {
        var operation = Guid.NewGuid().ToString("N");
        var allowedForeground = VoiceInputTarget.ForegroundWindow;
        try
        {
            VoiceInputFocusJournal.Write(_paths, operation, "capture", "explicit-open", stamp.Focus);
            var target = await Task.Run(() => _captureOpenTarget(stamp)).WaitAsync(TimeSpan.FromSeconds(3));
            if (!Current(session) || version != _targetCaptureVersion || _target is not null || _window?.IsVisible != true ||
                !VoiceInputTarget.IsOwnOrExpectedForeground(allowedForeground))
            { VoiceInputFocusJournal.Write(_paths, operation, "discard", "foreground-or-session-changed", stamp.Focus); return; }
            _target = target; _lastExternal = target; _targetError = "";
            SelectApplication(target.ApplicationPath); _window.ShowTarget(target); RefreshState();
            if (ReplaceRequested) await LoadTargetTextAsync(target);
            if (_window.IsVisible && ReferenceEquals(_target, target)) await _window.PlaceNearTargetAsync(target);
        }
        catch (Exception)
        {
            if (Current(session) && version == _targetCaptureVersion && _target is null)
            { _targetError = "入力欄を取得できません。ターゲットをドラッグしてください。"; _window?.ShowTarget(null, _targetError); }
            VoiceInputFocusJournal.Write(_paths, operation, "capture-failed", "explicit-open", stamp.Focus);
        }
    }

    private async Task CaptureTargetAndShowAsync(Recording recording, VoiceInputTarget.FocusStamp stamp)
    {
        var version = ++_targetCaptureVersion;
        _automaticTargetPending = true;
        try
        {
            var target = await Task.Run(() => VoiceInputTarget.CaptureFocused(stamp)).WaitAsync(TimeSpan.FromSeconds(3));
            if (!Current(recording.Session) || version != _targetCaptureVersion || !VoiceInputTarget.IsOwnOrExpectedForeground(stamp.Window)) return;
            _target = target; _lastExternal = target; _targetError = "";
        }
        catch (Exception ex) { if (Current(recording.Session)) _targetError = ex.Message; }
        finally
        {
            if (Current(recording.Session) && version == _targetCaptureVersion && VoiceInputTarget.IsOwnOrExpectedForeground(stamp.Window) &&
                _window is { IsVisible: true } window)
            {
                window.ShowTarget(_target, _targetError);
                _placedTarget = _target;
                Track(window.PlaceNearTargetAsync(_target));
                if (ReplaceRequested && _target is not null && !ReplacementReady) Track(LoadTargetTextAsync(_target));
                window.ShowLive(recording.Entry.LiveText);
            }
            if (version == _targetCaptureVersion) { _automaticTargetPending = false; TryAutomaticInput(); }
        }
    }

    public async Task PickTargetAsync(Point point)
    {
        if (_busy || _capture is not null || _stopping) return;
        var version = ++_targetCaptureVersion;
        _target = null; _loadedTarget = null; _lastExternal = null;
        SetBusy(true);
        try
        {
            var target = await Task.Run(() => VoiceInputTarget.CapturePoint(point));
            if (version != _targetCaptureVersion) return;
            SelectApplication(target.ApplicationPath); _target = target; _lastExternal = target; _targetError = "";
            if (Settings.ReplaceTargetText) await LoadTargetTextAsync(target);
            if (version == _targetCaptureVersion) Say("入力先と文字位置を変更しました。");
        }
        catch (Exception ex) { if (version == _targetCaptureVersion) { _targetError = ex.Message; Say(ex.Message); } }
        finally
        {
            SetBusy(false);
            if (version == _targetCaptureVersion)
            { _window?.ShowTarget(_target, _targetError); _placedTarget = _target; if (_window is not null) await _window.PlaceNearTargetAsync(_target); }
        }
    }
    public async Task SetReplaceTargetTextAsync(bool enabled)
    {
        _reediting = false;
        Settings = Settings with { ReplaceTargetText = enabled };
        PersistSettings(Settings); _loadedTarget = null;
        if (enabled && _target is not null) await LoadTargetTextAsync(_target);
        RefreshState();
    }
    private async Task LoadTargetTextAsync(VoiceInputTarget target)
    {
        var version = ++_targetLoadVersion;
        _loadingTarget = true;
        _loadedTarget = null;
        RefreshState();
        try
        {
            var snapshot = await Task.Run(target.RefreshSnapshot);
            if (version != _targetLoadVersion || !Settings.ReplaceTargetText || !ReferenceEquals(_target, target) || _window?.IsVisible != true) return;
            if (snapshot.OriginalText.Length > 16000) throw new InvalidOperationException("入力先が16000文字を超えるため読み込めません。");
            _target = snapshot; _loadedTarget = snapshot;
            _window.LoadTargetText(snapshot); _window.ShowTarget(snapshot); RefreshState();
        }
        catch (Exception ex) { if (version == _targetLoadVersion) { Say("現在の入力済文字列を取得できません: " + ex.Message); RefreshState(); } }
        finally { if (version == _targetLoadVersion) { _loadingTarget = false; RefreshState(); TryAutomaticInput(); } }
    }
}
