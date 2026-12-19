using EchoType.Core;
using EchoType.Windows;
using System.Collections.ObjectModel;
using System.ComponentModel;

namespace EchoType.App;

internal sealed class VoiceInputSession(AgentPaths paths)
{
    public CancellationTokenSource Cancellation { get; } = new();
    public VoiceInputCache Cache { get; } = new(paths);
    public int RecordingSequence { get; set; }
    public int FailureSequence { get; set; }
    public ObservableCollection<VoiceInputLogEntry> Entries { get; } = [];
    public bool Closed { get; set; }
    public int Pending => Entries.Count(e => !e.Finished);
}

internal readonly record struct DraftProgress(int Total, int Applied, int Failed, VoiceInputLogEntry? LatestFailure)
{
    public int Remaining => Total - Applied;
    public string Summary => Remaining == 0 ? "" :
        $"{Total}件中{Applied}件反映・残り{Remaining}件" + (Failed > 0 ? $"（失敗{Failed}件）" : "");

    public static DraftProgress From(IReadOnlyList<VoiceInputLogEntry> entries)
    {
        // 再試行は元の録音の最新結果だけを集計。認識成功と本文反映は別の段階。
        var seen = new HashSet<int>();
        int applied = 0, failed = 0;
        VoiceInputLogEntry? latestFailure = null;
        for (var i = entries.Count - 1; i >= 0; i--)
        {
            var entry = entries[i];
            if (entry.Discarded || !seen.Add(entry.RecordingNumber) || !entry.Finished) continue;
            if (entry.Results.FirstOrDefault() is not { Succeeded: true })
            {
                failed++;
                if (entry.Results.Length > 0 && (latestFailure is null || entry.FailureOrder > latestFailure.FailureOrder))
                    latestFailure = entry;
            }
            else if (entry.DraftHandled) applied++;
        }
        return new(seen.Count, applied, failed, latestFailure);
    }
}

public sealed class VoiceInputLogEntry : INotifyPropertyChanged
{
    public required int Number { get; init; }
    public int? RetrySourceNumber { get; init; }
    public int RecordingNumber => RetrySourceNumber ?? Number;
    public DateTimeOffset Started { get; } = DateTimeOffset.Now;
    public string Time => Started.ToString("HH:mm:ss");
    public double Seconds { get; set; }
    public string Status { get; set; } = "録音中";
    public string LiveText { get; set; } = "";
    public string LiveEngine { get; set; } = "windows";
    public string LiveError { get; set; } = "";
    public string CachePath { get; set; } = "";
    public string FileName => Path.GetFileName(CachePath);
    public bool CanReplay => CachePath.Length > 0;
    public AsrResult[] Results { get; set; } = [];
    public SpeechSegment? Metadata { get; set; }
    public VoiceInputSettings? RecognitionSettings { get; set; }
    internal bool Discarded { get; set; }
    internal int FailureOrder { get; set; }
    public bool DraftHandled { get; set; }
    public bool Finished { get; set; }
    public bool LiveFinished { get; set; }
    public string Details => (LiveEngine.Length == 0 ? "" : $"{LiveEngine} 途中認識: {LiveText}\n{LiveError}\n") + string.Join("\n", Results.Select(r => $"{RecognitionSettings?.FinalSpeech().Model}: 待ち {r.PendingSeconds + r.QueueSeconds:F2}秒 / 認識 {r.RecognitionSeconds ?? r.ProcessingSeconds:F2}秒 / {r.Text} {r.Error}"));
    public event PropertyChangedEventHandler? PropertyChanged;
    public void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(""));
}
