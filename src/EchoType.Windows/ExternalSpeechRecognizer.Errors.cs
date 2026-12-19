using EchoType.Core;
using System.Net.Http;
using System.Text.Json;

namespace EchoType.Windows;

public static partial class ExternalSpeechRecognizer
{
    private static async Task<string> RecognitionStatusErrorAsync(HttpResponseMessage response, ExternalSpeechMode mode,
        CancellationToken cancellation)
    {
        var status = (int)response.StatusCode;
        if (mode is not (ExternalSpeechMode.OpenAI or ExternalSpeechMode.Gemini) || status is not (400 or 401 or 403))
            return StatusError(status, mode);

        try
        {
            using var body = await ReadJsonAsync(response.Content, cancellation, 16_384).ConfigureAwait(false);
            if (body.RootElement.ValueKind != JsonValueKind.Object || !body.RootElement.TryGetProperty("error", out var error) ||
                error.ValueKind != JsonValueKind.Object) return StatusError(status, mode);

            if (mode == ExternalSpeechMode.OpenAI && ReadString(error, "code") == "invalid_api_key")
                return $"OpenAIがAPIキーを無効と判定しました。OpenAI Platformで発行したキーを保存し直してください（HTTP {status}）。";
            if (mode == ExternalSpeechMode.Gemini && error.TryGetProperty("details", out var details) && details.ValueKind == JsonValueKind.Array)
            {
                foreach (var detail in details.EnumerateArray())
                {
                    switch (ReadString(detail, "reason"))
                    {
                        case "SERVICE_DISABLED":
                            return $"Google CloudのプロジェクトでGenerative Language APIを有効にしてください（HTTP {status}）。";
                        case "API_KEY_SERVICE_BLOCKED":
                            return $"Google CloudでGenerative Language APIを有効にし、キーのAPI制限で同APIを許可してください（HTTP {status}）。";
                        case "API_KEY_INVALID":
                            return $"GeminiがAPIキーを無効と判定しました。Google AI Studioで発行したキーを保存し直してください（HTTP {status}）。";
                    }
                }
            }
        }
        catch (Exception error) when (error is JsonException or HttpRequestException or IOException)
        {
            // 公式APIでも、応答の本文を取得できるとは限らない。
        }
        return StatusError(status, mode);
    }

    private static string StatusError(int status, ExternalSpeechMode mode) => status switch
    {
        403 when mode == ExternalSpeechMode.Gemini => "Geminiにアクセスできません。Google CloudでGenerative Language APIの有効化、キーのAPI制限、モデルの利用権限を確認してください（HTTP 403）。",
        400 or 401 when mode == ExternalSpeechMode.Gemini => $"GeminiのAPIキー、プロジェクト権限、モデルの利用条件を確認してください（HTTP {status}）。",
        401 or 403 when mode == ExternalSpeechMode.OpenAI => $"OpenAIのAPIキーとプロジェクト権限を確認してください（HTTP {status}）。",
        404 when mode is ExternalSpeechMode.Gemini or ExternalSpeechMode.OpenAI => "指定した文字起こしモデルが見つかりません（HTTP 404）。",
        429 when mode is ExternalSpeechMode.Gemini or ExternalSpeechMode.OpenAI => "APIの利用上限に達したか、送信頻度が高すぎます。利用枠や請求設定を確認してください（HTTP 429）。",
        401 or 403 => $"外部音声認識の接続権限を確認してください（HTTP {status}）。",
        404 when mode == ExternalSpeechMode.SpeechCpp => "speech.cppに指定した認識モデルが読み込まれていません（HTTP 404）。",
        503 when mode == ExternalSpeechMode.SpeechCpp => "speech.cppがモデルを準備しています（HTTP 503）。",
        503 when mode == ExternalSpeechMode.TranscriptionServer => "TranscriptionServerが受付できません。管理画面で準備状態を確認してください（HTTP 503）。",
        _ => $"外部音声認識に失敗しました（HTTP {status}）。"
    };
}
