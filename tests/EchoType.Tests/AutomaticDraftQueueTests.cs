using EchoType.App;
using EchoType.Core;

internal static class AutomaticDraftQueueTests
{
    public static Task Run()
    {
        const string engine = AsrEngines.ExternalTranscription;
        var first = new VoiceInputLogEntry { Number = 1 };
        var second = new VoiceInputLogEntry { Number = 2, Results = [new(engine, " 後 ", 0)] };
        var queue = new AutomaticDraftQueue();
        queue.Add(first);
        queue.Add(second);
        if (queue.FirstFailed || queue.ReadyPrefix().Length != 0)
            throw new InvalidOperationException("未完了の先頭を追い越しました。");

        first.Results = [new(engine, "", 0, "認識失敗")];
        if (!queue.FirstFailed || queue.ReadyPrefix().Length != 0)
            throw new InvalidOperationException("先頭の失敗で停止しませんでした。");

        var retry = new VoiceInputLogEntry { Number = 3, RetrySourceNumber = 1, Results = [new(engine, " 前 ", 0)] };
        queue.Retry(first, retry);
        var ready = queue.ReadyPrefix();
        if (!first.DraftHandled || retry.DraftHandled || second.DraftHandled || queue.Count != 2 ||
            AutomaticDraftQueue.Candidate(ready) != "前後" || !queue.ReadyPrefix().SequenceEqual(ready))
            throw new InvalidOperationException("再試行の位置または未採用の本文が変わりました。");

        queue.MarkHandled(ready);
        if (queue.Count != 0 || !retry.DraftHandled || !second.DraftHandled)
            throw new InvalidOperationException("挿入済みの録音が残っています。");
        return Task.CompletedTask;
    }
}
