namespace EchoType.App;

internal static class WindowTitle
{
    public static string Version { get; } = FormatVersion(typeof(WindowTitle).Assembly.GetName().Version!);

    private static string FormatVersion(Version version) => version.ToString(version.Revision > 0 ? 4 : 3);

    public static string Create(string? page = null) => string.IsNullOrEmpty(page)
        ? $"EchoType - ver {Version}"
        : $"{page} - EchoType - ver {Version}";
}
