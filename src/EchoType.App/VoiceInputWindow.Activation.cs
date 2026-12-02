using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace EchoType.App;

public partial class VoiceInputWindow
{
    internal bool IsPassiveOverlay { get; private set; }

    internal void SetOverlayActivation(bool passive)
    {
        IsPassiveOverlay = passive;
        ShowActivated = !passive;
        if (PresentationSource.FromVisual(this) is HwndSource source) ApplyActivationStyle(source.Handle);
        EditOverlayButton.Visibility = passive ? Visibility.Visible : Visibility.Collapsed;
        Editor.IsReadOnly = passive || _busy;
    }

    private void InitializeOverlayActivation()
    {
        SourceInitialized += (_, _) =>
        {
            if (PresentationSource.FromVisual(this) is HwndSource source)
            {
                ApplyActivationStyle(source.Handle);
                source.AddHook(OverlayMouseActivate);
            }
        };
    }

    private nint OverlayMouseActivate(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != 0x0021 || !IsPassiveOverlay) return 0; // WM_MOUSEACTIVATE
        handled = true;
        return 3; // MA_NOACTIVATE。クリックはボタンへ渡す。
    }

    private void ApplyActivationStyle(nint handle)
    {
        const int exStyle = -20, noActivate = 0x08000000;
        var style = GetWindowStyle(handle, exStyle);
        SetWindowStyle(handle, exStyle, IsPassiveOverlay ? style | noActivate : style & ~noActivate);
    }

    private void EditOverlay_Click(object sender, RoutedEventArgs e) => ActivateForEditing();

    internal void ActivateForEditing()
    {
        SetOverlayActivation(false);
        FocusDraft();
    }

    public void FocusDraft()
    {
        if (!IsVisible || SettingsOpen || IsPassiveOverlay) return;
        var handle = new WindowInteropHelper(this).Handle;
        _controller.RecordEditorFocus(handle);
        Activate();
        // WPF内の論理フォーカスだけでは外部アプリへのキー配送が止まらない。
        if (!ActivateNativeWindow(handle)) { SetStatus("音声入力画面をアクティブにできません。編集欄をクリックしてください。"); return; }
        Editor.Focus(); Keyboard.Focus(Editor);
    }
    internal static bool ActivateNativeWindow(nint handle)
    {
        if (GetForegroundWindow() == handle) return true;
        SetForegroundWindow(handle);
        if (GetForegroundWindow() != handle)
        {
            var foregroundThread = GetWindowThreadProcessId(GetForegroundWindow(), out _);
            var currentThread = GetCurrentThreadId();
            var attached = foregroundThread != 0 && foregroundThread != currentThread && AttachThreadInput(currentThread, foregroundThread, true);
            try { SetForegroundWindow(handle); SetActiveWindow(handle); }
            finally { if (attached) AttachThreadInput(currentThread, foregroundThread, false); }
        }
        return GetForegroundWindow() == handle;
    }
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int process);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern nint SetActiveWindow(nint window);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowStyle(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowStyle(nint window, int index, int value);
}
