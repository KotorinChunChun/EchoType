using EchoType.Windows;

namespace EchoType.App;

internal sealed class StartupOptions(string[] args)
{
    // 構文エラー時にも起動方法に応じて表示先を決めるため、検証前から参照する。
    public bool Migrate { get; } = args.Contains("--migrate-desktop-agent");
    public bool Smoke { get; } = args.Contains("--smoke-ui");
    public bool Isolated { get; } = args.Contains("--smoke-ui") || args.Contains("--smoke-management");
    public bool Background { get; } = args.Contains("--startup");

    public (string DataRoot, string? SourceRoot, string LaunchOrigin) Resolve()
    {
        var options = new Dictionary<string, string?>();
        for (var i = 0; i < args.Length; i++)
        {
            var name = args[i];
            var value = name switch
            {
                "--open" or "--startup" or "--migrate-desktop-agent" or "--smoke-ui" or "--smoke-management" => null,
                "--data-root" or "--source-root" when i + 1 < args.Length && !args[i + 1].StartsWith("--") => args[++i],
                "--launch-origin" when i + 1 < args.Length && args[i + 1] is "host_manual" or "direct_task" or "via_kotorintoys" => args[++i],
                _ => throw new ArgumentException("起動オプションを確認してください。")
            };
            if (!options.TryAdd(name, value)) throw new ArgumentException("起動オプションが重複しています。");
        }
        if (options.ContainsKey("--source-root") && !Migrate)
            throw new ArgumentException("--source-root は移行時だけ使用できます。");
        if (Isolated && !options.ContainsKey("--data-root"))
            throw new ArgumentException("画面試験には --data-root が必要です。");
        if (Migrate && (Isolated || Background || options.ContainsKey("--open") || options.ContainsKey("--launch-origin")))
            throw new ArgumentException("移行は単独で実行してください。");
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.GetValueOrDefault("--data-root") ?? AgentPaths.DefaultRoot));
        if (Isolated && string.Equals(root, AgentPaths.DefaultRoot, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("画面試験には専用の保存先を指定してください。");
        return (root, options.GetValueOrDefault("--source-root"), options.GetValueOrDefault("--launch-origin") ?? "standalone");
    }
}
