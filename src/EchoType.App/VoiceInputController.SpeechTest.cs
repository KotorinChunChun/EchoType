using EchoType.Windows;

namespace EchoType.App;

public sealed partial class VoiceInputController
{
    private bool _testingMicrophone;

    internal async Task<(InputDevice Device, double Peak, SpeechSegment? Sample)> CaptureSpeechTestAsync(bool keep,
        Action<double> showLevel, CancellationToken cancellation)
    {
        if (_noAudio || _paused || _sessionLocked || _stopping || ConfigurationLocked || _testingMicrophone)
            throw new InvalidOperationException("録音を利用できる状態でマイクをテストしてください。");
        var device = ResolveDevice();
        _testingMicrophone = true;
        StopMonitor();
        try
        {
            using var capture = new VoiceInputCapture(_openInput(device), 4, monitorOnly: !keep);
            var interrupted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            capture.Interrupted += () => interrupted.TrySetResult();
            capture.Start();
            var peak = 0d;
            for (var tick = 0; tick < 30; tick++)
            {
                await Task.WhenAny(Task.Delay(100, cancellation), interrupted.Task);
                cancellation.ThrowIfCancellationRequested();
                if (interrupted.Task.IsCompleted) throw new InvalidOperationException("マイクが途中で停止しました。");
                peak = Math.Max(peak, capture.Meter().Peak);
                showLevel(peak);
            }
            var sample = await capture.StopAsync(keep);
            if (cancellation.IsCancellationRequested)
            {
                if (sample is not null) Array.Clear(sample.Wave);
                cancellation.ThrowIfCancellationRequested();
            }
            return (device, peak, sample);
        }
        finally
        {
            _testingMicrophone = false;
            VisibilityChanged();
        }
    }
}
