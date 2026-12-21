using EchoType.App;
using EchoType.Windows;
using Microsoft.Win32.SafeHandles;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;

internal static class ManagementDiagnostics
{
    public static async Task VerifyAsync(Process child, string root, string executable, bool timeoutTest)
    {
        var name = EchoTypeManagement.PipeName(root);
        if (name == EchoTypeManagement.PipeName(AgentPaths.DefaultRoot))
            throw new InvalidOperationException("通常の管理窓口は試験に使用できません。");

        using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutTest ? 3 : 60));
        void Exited(object? sender, EventArgs args) => startup.Cancel();
        child.Exited += Exited;
        child.EnableRaisingEvents = true;
        JsonElement status;
        try
        {
            status = await RequestAsync(name, child.Id, "status", startup.Token);
        }
        catch (OperationCanceledException) when (child.HasExited)
        {
            throw new InvalidOperationException($"管理窓口の準備前に試験版が終了しました（{child.ExitCode}）。");
        }
        catch (OperationCanceledException) when (timeoutTest)
        {
            Console.WriteLine("管理窓口のない試験プロセスの待機期限を確認しました。");
            return;
        }
        catch (OperationCanceledException ex)
        {
            throw new TimeoutException("試験版の管理窓口から60秒以内に応答がありませんでした。", ex);
        }
        finally { child.Exited -= Exited; }

        try
        {
            var version = FileVersionInfo.GetVersionInfo(executable).ProductVersion?.Split('+')[0];
            child.Refresh();
            if (timeoutTest || status.GetProperty("protocolVersion").GetInt32() != 2 ||
                !status.GetProperty("ready").GetBoolean() || status.GetProperty("result").GetString() != "completed" ||
                status.GetProperty("version").GetString() != version ||
                status.GetProperty("launchOrigin").GetString() != "host_manual" || child.MainWindowHandle != 0)
                throw new InvalidOperationException("版・管理状態・起動経路・無表示の確認に失敗しました。");
            Console.WriteLine($"管理起動 v{version} PID {child.Id} を確認しました。");
        }
        finally
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var response = await RequestAsync(name, child.Id, "stop", stop.Token);
            if (response.GetProperty("result").GetString() != "accepted")
                throw new InvalidOperationException("試験版の停止要求が拒否されました。");
            await child.WaitForExitAsync(stop.Token);
            Console.WriteLine($"隔離した管理窓口から停止 / 終了コード {child.ExitCode}");
        }
    }

    private static async Task<JsonElement> RequestAsync(string name, int expectedPid, string command, CancellationToken token)
    {
        using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(token);
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var pid) || pid != expectedPid)
            throw new IOException("試験用の子プロセスと管理窓口の PID が一致しません。");
        var requestId = Guid.NewGuid().ToString();
        var request = JsonSerializer.Serialize(new { command, expectedPid, requestId });
        using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(pipe, leaveOpen: true);
        await writer.WriteLineAsync(request.AsMemory(), token);
        using var reply = JsonDocument.Parse(await reader.ReadLineAsync(token) ?? "");
        if (reply.RootElement.GetProperty("pid").GetInt32() != expectedPid ||
            reply.RootElement.GetProperty("requestId").GetString() != requestId)
            throw new IOException("試験用の管理応答が要求と一致しません。");
        return reply.RootElement.Clone();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverPid);
}
