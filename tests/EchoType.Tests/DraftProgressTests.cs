using EchoType.App;
using EchoType.Core;

internal static class DraftProgressTests
{
    public static Task Run()
    {
        const string engine = AsrEngines.ExternalTranscription;
        var first = new VoiceInputLogEntry { Number = 1, Finished = true, FailureOrder = 2, Results = [new(engine, "", 0, "失敗1")] };
        var second = new VoiceInputLogEntry { Number = 2, Finished = true, FailureOrder = 1, Results = [new(engine, "", 0, "失敗2")] };
        var discarded = new VoiceInputLogEntry { Number = 3, Finished = true, DraftHandled = true, Discarded = true };
        var entries = new List<VoiceInputLogEntry> { first, second, discarded };
        if (DraftProgress.From(entries) != new DraftProgress(2, 0, 2, first))
            throw new InvalidOperationException("最後に表示した失敗と移動先が異なります。");

        var retry = new VoiceInputLogEntry { Number = 4, RetrySourceNumber = 1 };
        entries.Add(retry);
        if (DraftProgress.From(entries) != new DraftProgress(2, 0, 1, second))
            throw new InvalidOperationException("再試行中の元の失敗を数えています。");
        retry.Finished = true;
        retry.Results = [new(engine, "成功", 0)];
        retry.DraftHandled = true;
        entries.Add(new VoiceInputLogEntry { Number = 5, RetrySourceNumber = 2, Finished = true,
            FailureOrder = 3, Results = [new(engine, "", 0, "再試行失敗")] });
        if (DraftProgress.From(entries) != new DraftProgress(2, 1, 1, entries[^1]))
            throw new InvalidOperationException("最新の失敗行と反映済みの件数が異なります。");
        return Task.CompletedTask;
    }
}
