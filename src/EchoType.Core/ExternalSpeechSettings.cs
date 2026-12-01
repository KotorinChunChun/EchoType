namespace EchoType.Core;

public enum ExternalSpeechMode { Local, Server, ApiKey, SpeechCpp, TranscriptionServer, WindowsDebug, OpenAI, Gemini }

public sealed record ExternalSpeechSettings
{
    public ExternalSpeechMode Mode { get; init; }
    public string Endpoint { get; init; } = "";
    public string Model { get; init; } = "";
    public string ApiKey { get; init; } = "";
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Enabled => Mode != ExternalSpeechMode.Local;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool RequiresApiKey => Mode is ExternalSpeechMode.ApiKey or ExternalSpeechMode.OpenAI or ExternalSpeechMode.Gemini;

    public static ExternalSpeechSettings? CloudPreset(ExternalSpeechMode mode) => mode switch
    {
        ExternalSpeechMode.OpenAI => new() { Mode = mode, Endpoint = "https://api.openai.com/v1/audio/transcriptions", Model = "gpt-transcribe" },
        ExternalSpeechMode.Gemini => new() { Mode = mode, Endpoint = "https://generativelanguage.googleapis.com/v1beta/interactions", Model = "gemini-3.5-flash" },
        _ => null
    };

    public static ExternalSpeechSettings SpeechCppDefault { get; } = new()
    {
        Mode = ExternalSpeechMode.SpeechCpp,
        Endpoint = "http://127.0.0.1:8080/v1/audio/transcriptions"
    };
    public static ExternalSpeechSettings TranscriptionServerDefault { get; } = new()
    {
        Mode = ExternalSpeechMode.TranscriptionServer,
        Endpoint = "http://127.0.0.1:8769/v1/audio/transcriptions"
    };
    public static ExternalSpeechSettings WindowsDebugDefault { get; } = new()
    {
        Mode = ExternalSpeechMode.WindowsDebug,
        Model = "Windows標準（デバッグ）"
    };

    public Uri ValidateAddress()
    {
        if (CloudPreset(Mode) is { } preset) return new(preset.Endpoint);
        if (Mode is not (ExternalSpeechMode.Server or ExternalSpeechMode.ApiKey or ExternalSpeechMode.SpeechCpp or ExternalSpeechMode.TranscriptionServer) ||
            !Uri.TryCreate(Endpoint, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host) ||
            !(uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)) ||
            uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
            throw new InvalidOperationException("外部認識のURLにはHTTPSを指定してください。このPC内の接続にはHTTPも指定できます。");
        if (Mode == ExternalSpeechMode.SpeechCpp &&
            (!uri.IsLoopback || uri.AbsolutePath != "/v1/audio/transcriptions" || uri.Query.Length != 0))
            throw new InvalidOperationException("speech.cppには、このPC内の /v1/audio/transcriptions のURLを指定してください。");
        if (Mode == ExternalSpeechMode.TranscriptionServer &&
            (uri.AbsolutePath != "/v1/audio/transcriptions" || uri.Query.Length != 0))
            throw new InvalidOperationException("TranscriptionServerの /v1/audio/transcriptions のURLを指定してください。");
        return uri;
    }

    public Uri ValidateConnection()
    {
        var uri = ValidateAddress();
        if ((Mode == ExternalSpeechMode.ApiKey || RequiresApiKey && !string.IsNullOrEmpty(ApiKey)) && !IsValidApiKey(ApiKey))
            throw new InvalidOperationException("接続・モデル管理で、この接続のAPIキーを入力してください。");
        return uri;
    }

    public static bool IsValidApiKey(string? value) =>
        value is { Length: > 0 and <= 4096 } && value.All(c => c is >= '!' and <= '~');

    public Uri ValidateEndpoint()
    {
        var uri = ValidateConnection();
        if (string.IsNullOrWhiteSpace(Model) || Model.Length > 200 || Model.Any(char.IsControl))
            throw new InvalidOperationException("外部認識のモデル名を指定してください。");
        return uri;
    }

    public void ValidateForRecognition()
    {
        if (Mode != ExternalSpeechMode.WindowsDebug) ValidateEndpoint();
    }
}
