using EchoType.Core;

namespace EchoType.App;

/// <summary>設定ダイアログ内の編集内容。保存まで共通設定を変更しない。</summary>
internal sealed class SpeechSettingsDraft(VoiceInputSettings settings)
{
    public List<SpeechConnection> Connections { get; } = settings.SpeechConnections.ToList();
    public List<RegisteredSpeechModel> Models { get; } = settings.SpeechModels.ToList();
    public SpeechSelection? Final { get; set; } = settings.FinalSelection;
    public SpeechSelection? Preview { get; set; } = settings.PreviewSelection;

    public ExternalSpeechSettings Resolve(SpeechSelection selection) =>
        selection.ConnectionId == SpeechConnection.WindowsDebug.Id
            ? SpeechConnection.WindowsDebug.Settings
            : Connections.Single(item => item.Id == selection.ConnectionId).Settings with { Model = selection.Model };

    public void ReconcileSelections()
    {
        Final = Retained(Final);
        Preview = Retained(Preview);
    }

    private SpeechSelection? Retained(SpeechSelection? selection) =>
        selection is null || selection.ConnectionId == SpeechConnection.WindowsDebug.Id ||
        Models.Any(item => item.Selection == selection) ? selection : null;

    public VoiceInputSettings Apply(VoiceInputSettings source, bool live)
    {
        if (live && Preview is null)
            throw new InvalidOperationException("即時表示用のモデルを選んでください。");
        return source with
        {
            ExternalSpeech = new(), LiveSpeech = new(),
            SpeechConnections = Connections.ToArray(), SpeechModels = Models.ToArray(),
            FinalSelection = Final, PreviewSelection = Preview, LiveDisplayEnabled = live
        };
    }
}
