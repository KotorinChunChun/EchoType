using EchoType.Core;

namespace EchoType.App;

/// <summary>確定認識の完了順にかかわらず、下書きへ録音順に渡す。</summary>
internal sealed class AutomaticDraftQueue
{
    private readonly List<VoiceInputLogEntry> _entries = [];

    public int Count => _entries.Count;
    public bool FirstFailed => _entries.Count > 0 && _entries[0].Results.Any(result =>
        result.EngineId == AsrEngines.ExternalTranscription && !result.Succeeded);

    public void Clear() => _entries.Clear();
    public void Add(VoiceInputLogEntry entry) => _entries.Add(entry);
    public void Discard(VoiceInputLogEntry entry) => _entries.RemoveAll(item => ReferenceEquals(item, entry));

    public void Retry(VoiceInputLogEntry previous, VoiceInputLogEntry retry)
    {
        var index = _entries.IndexOf(previous);
        Discard(previous);
        previous.DraftHandled = true;
        _entries.Insert(index < 0 ? Count : index, retry);
    }

    // 文字数超過で編集欄が受け取れない場合に備え、挿入成功まで取り出さない。
    public VoiceInputLogEntry[] ReadyPrefix() => _entries.TakeWhile(entry =>
        entry.Results.Any(result => result.EngineId == AsrEngines.ExternalTranscription && result.Succeeded)).ToArray();

    public static string Candidate(VoiceInputLogEntry[] ready) => string.Concat(ready.Select(entry =>
        entry.Results.First(result => result.EngineId == AsrEngines.ExternalTranscription).Text.Trim()));

    public void MarkHandled(VoiceInputLogEntry[] ready)
    {
        foreach (var entry in ready)
        {
            _entries.Remove(entry);
            entry.DraftHandled = true;
        }
    }
}
