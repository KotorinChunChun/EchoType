using EchoType.Core;
using System.Net.Http;
using System.Text.Json;

namespace EchoType.Windows;

public static partial class ExternalSpeechRecognizer
{
    private const string PreparationMessage = "TranscriptionServerは文字起こしの受付準備中です。管理画面で状態を確認してください。";

    public static Task<TranscriptionModel[]> ListTranscriptionModelsAsync(ExternalSpeechSettings settings, CancellationToken cancellation) =>
        ListTranscriptionModelsAsync(SelectConnection(settings), settings, cancellation);

    internal static async Task<TranscriptionModel[]> ListTranscriptionModelsAsync(HttpClient connection,
        ExternalSpeechSettings settings, CancellationToken cancellation)
    {
        var endpoint = settings.ValidateAddress();
        if (settings.Mode != ExternalSpeechMode.TranscriptionServer)
            throw new InvalidOperationException("TranscriptionServerの接続方式を選んでください。");
        var session = await GetTranscriptionServerSessionAsync(connection, endpoint, cancellation).ConfigureAwait(false);
        if (!session.AcceptingJobs) throw new InvalidOperationException(PreparationMessage);
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(endpoint, "/v1/models"));
        request.Headers.Add("X-Local-Token", session.Token);
        using var body = await ReadTranscriptionServerJsonAsync(connection, request, cancellation).ConfigureAwait(false);
        return ParseModels(body.RootElement);
    }

    private static TranscriptionModel[] ParseModels(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("TranscriptionServerのモデル一覧の応答形式を確認してください。");
        var models = new Dictionary<string, TranscriptionModel>(StringComparer.Ordinal);
        foreach (var row in data.EnumerateArray())
        {
            var id = ReadString(row, "id");
            if (string.IsNullOrWhiteSpace(id) || id.Length > 200 || id.Any(char.IsControl) ||
                id.StartsWith("diarization/", StringComparison.Ordinal)) continue;
            if (!row.TryGetProperty("x_meeting", out var metadata) || metadata.ValueKind != JsonValueKind.Object) continue;
            var task = ReadString(metadata, "task");
            if (task is not (null or "transcription")) continue;
            var availability = ReadString(metadata, "availability");
            if (metadata.TryGetProperty("available", out var available) && available.ValueKind == JsonValueKind.False &&
                availability != "download_on_first_use") continue;
            var label = ReadString(metadata, "label");
            var display = string.IsNullOrWhiteSpace(label) ? id : $"{label} ({id})";
            if (availability == "download_on_first_use") display += "・初回取得";
            if (availability == "provider") display += "・サーバー経由の外部API";
            models.TryAdd(id, new(id, display));
        }
        return [.. models.Values];
    }

    private static async Task<(string Token, bool AcceptingJobs)> GetTranscriptionServerSessionAsync(
        HttpClient connection, Uri endpoint, CancellationToken cancellation)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(endpoint, "/api/health"));
        using var body = await ReadTranscriptionServerJsonAsync(connection, request, cancellation).ConfigureAwait(false);
        var root = body.RootElement;
        var auth = ReadString(root, "authMode");
        if (ReadString(root, "appId") != "meeting-transcriber" ||
            !root.TryGetProperty("protocolVersion", out var version) || version.ValueKind != JsonValueKind.Number ||
            !version.TryGetInt32(out var protocol) || protocol != 3)
            throw new InvalidOperationException("TranscriptionServerの接続先とプロトコルを確認してください。");
        if (auth != "lan" && !(auth == "local" && endpoint.IsLoopback))
            throw new InvalidOperationException("TranscriptionServerのlocalまたはlan認証で接続してください。");
        var token = ReadString(root, "token");
        if (string.IsNullOrEmpty(token) || token.Length > 4096 || token.Any(c => c is < '!' or > '~'))
            throw new InvalidOperationException("TranscriptionServerの接続トークンを取得できませんでした。");
        return (token, root.TryGetProperty("acceptingJobs", out var accepting) && accepting.ValueKind == JsonValueKind.True);
    }

    private static async Task<JsonDocument> ReadTranscriptionServerJsonAsync(HttpClient connection,
        HttpRequestMessage request, CancellationToken cancellation)
    {
        try
        {
            using var response = await connection.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException(StatusError((int)response.StatusCode, ExternalSpeechMode.TranscriptionServer));
            return await ReadJsonAsync(response.Content, cancellation).ConfigureAwait(false);
        }
        catch (JsonException) { throw new InvalidOperationException("TranscriptionServerから有効なJSONを取得できませんでした。"); }
        catch (Exception error) when (error is HttpRequestException or IOException)
        { throw new InvalidOperationException("TranscriptionServerと通信できません。起動状態とURLを確認してください。"); }
    }
}
