using EchoType.Core;
using System.Security.Cryptography;
using System.Text;

namespace EchoType.Windows;

internal static class CloudSpeechKeys
{
    private const string DefaultDirectory = @"C:\AI\env\EchoType";

    public static string Resolve(ExternalSpeechSettings settings, string? directory)
    {
        if (settings.Mode is not (ExternalSpeechMode.OpenAI or ExternalSpeechMode.Gemini))
            return settings.ApiKey;

        var path = Path.Combine(directory ?? DefaultDirectory, settings.Mode + ".dpapi");
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var length = file.Length;
            if (length is 0 or > 65_536) throw new IOException();
            var encrypted = new byte[(int)length];
            file.ReadExactly(encrypted);
            var plain = SecureStore.Unprotect(encrypted);
            try
            {
                var key = Encoding.Unicode.GetString(plain);
                if (!ExternalSpeechSettings.IsValidApiKey(key)) throw new IOException();
                return key;
            }
            finally { Array.Clear(plain); }
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            if (ExternalSpeechSettings.IsValidApiKey(settings.ApiKey)) return settings.ApiKey;
            throw new InvalidOperationException($"{settings.Mode}のAPIキーをPowerShellのキー入力画面でC:\\AI\\env\\EchoTypeに保存してください。");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
        {
            throw new InvalidOperationException($"{settings.Mode}のAPIキーを読み込めません。EchoTypeと同じWindowsユーザーのキー入力画面で保存し直してください。");
        }
    }
}
