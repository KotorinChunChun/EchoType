using EchoType.App;
using EchoType.Windows;

internal static class StartupOptionsTests
{
    public static Task Run()
    {
        var defaults = new StartupOptions([]).Resolve();
        if (defaults.DataRoot != AgentPaths.DefaultRoot || defaults.LaunchOrigin != "standalone" || defaults.SourceRoot is not null)
            throw new InvalidOperationException("通常起動の既定値が変わっています。");

        var root = Path.Combine(AppContext.BaseDirectory, "test-output", "startup");
        var startup = new StartupOptions(["--startup", "--data-root", root, "--launch-origin", "via_kotorintoys"]);
        var managed = startup.Resolve();
        if (!startup.Background || startup.Isolated || managed.DataRoot != root || managed.LaunchOrigin != "via_kotorintoys")
            throw new InvalidOperationException("管理起動の保存先または起動元が異なります。");

        Reject("--startup", "--startup");
        Reject("--launch-origin", "unknown");
        Reject("--smoke-ui");
        Reject("--smoke-management", "--data-root", AgentPaths.DefaultRoot);
        Reject("--source-root", root);
        Reject("--migrate-desktop-agent", "--startup");
        Reject("--migrate-desktop-agent", "--open");
        return Task.CompletedTask;
    }

    private static void Reject(params string[] args)
    {
        try { new StartupOptions(args).Resolve(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("不正な起動引数を受理しました。");
    }
}
