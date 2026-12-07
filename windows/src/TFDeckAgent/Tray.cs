using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace TFDeck.Agent;

/// <summary>
/// 알림 영역(작업 표시줄 오른쪽)의 TF Deck 아이콘. 누르면 설정 앱을 열고, 오른쪽 클릭 메뉴에서 TF Deck 을 끝낸다.
/// 일하는 쪽이 띄우므로 백그라운드가 떠 있는 동안만 보인다. 작업 표시줄이 밝으면 검게, 어두우면 희게 그린다.
/// 일하는 쪽의 Dispatcher 스레드에서 만든다.
/// </summary>
internal sealed class Tray
{
    private const int CallbackMessage = 0x8001; // WM_APP + 1
    private const int OpenCommand = 1;
    private const int QuitCommand = 2;

    private readonly HwndSource window;
    private readonly IntPtr handle;
    private readonly int taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly Action open;
    private readonly Action quit;
    private IntPtr icon;

    public Tray(Action open, Action quit)
    {
        this.open = open;
        this.quit = quit;
        // 보이지 않는 창. 메시지 전용 창은 탐색기가 다시 떴다는 TaskbarCreated 를 받지 못해 보통 창으로 만든다.
        window = new HwndSource(new HwndSourceParameters("TF Deck") { WindowStyle = 0, Width = 0, Height = 0 });
        handle = window.Handle;
        window.AddHook(WndProc);
        Add();
    }

    /// <summary>아이콘을 거둔다. 거두지 않고 끝나면 마우스를 올릴 때까지 빈 아이콘이 남는다. 어느 스레드에서 불러도 된다.</summary>
    public void Remove()
    {
        var data = Data(0);
        Shell_NotifyIcon(NimDelete, ref data);
    }

    private void Add()
    {
        Redraw();
        var data = Data(NifMessage | NifIcon | NifTip | NifShowTip);
        Shell_NotifyIcon(NimAdd, ref data);
        // 클릭은 NIN_SELECT, 오른쪽 클릭은 WM_CONTEXTMENU 로 받는다
        data.uVersion = 4;
        Shell_NotifyIcon(NimSetVersion, ref data);
    }

    private void Redraw()
    {
        var old = icon;
        icon = DrawIcon();
        if (old != IntPtr.Zero) DestroyIcon(old);
    }

    private NotifyIconData Data(int flags) => new()
    {
        cbSize = Marshal.SizeOf<NotifyIconData>(),
        hWnd = handle,
        uID = 1,
        uFlags = flags,
        uCallbackMessage = CallbackMessage,
        hIcon = icon,
        szTip = "TF Deck",
    };

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == CallbackMessage)
        {
            switch ((int)(lParam.ToInt64() & 0xFFFF))
            {
                case NinSelect or NinKeySelect:
                    Open();
                    break;
                case WmContextMenu:
                    // 메뉴를 띄울 자리 (화면 좌표)
                    ShowMenu((short)(wParam.ToInt64() & 0xFFFF), (short)((wParam.ToInt64() >> 16) & 0xFFFF));
                    break;
            }
            handled = true;
        }
        else if (msg == taskbarCreated)
        {
            // 탐색기가 다시 뜨면 아이콘이 사라진다
            Add();
        }
        else if (msg == WmSettingChange && lParam != IntPtr.Zero && Marshal.PtrToStringUni(lParam) == "ImmersiveColorSet")
        {
            // 밝게·어둡게가 바뀌었다
            Redraw();
            var data = Data(NifIcon);
            Shell_NotifyIcon(NimModify, ref data);
        }
        return IntPtr.Zero;
    }

    private void ShowMenu(int x, int y)
    {
        var menu = CreatePopupMenu();
        try
        {
            AppendMenu(menu, MfString, OpenCommand, "TF Deck 열기");
            AppendMenu(menu, MfSeparator, 0, null);
            AppendMenu(menu, MfString, QuitCommand, "TF Deck 끝내기");
            SetMenuDefaultItem(menu, OpenCommand, 0);
            // 메뉴 밖을 누르면 닫히도록 먼저 앞으로 나오고, 끝나면 빈 메시지를 보낸다 (TrackPopupMenu 문서의 방법)
            SetForegroundWindow(handle);
            var align = GetSystemMetrics(SmMenuDropAlignment) != 0 ? TpmRightAlign : 0;
            var command = TrackPopupMenuEx(menu, TpmReturnCmd | TpmRightButton | TpmBottomAlign | align, x, y, handle, IntPtr.Zero);
            PostMessage(handle, 0, IntPtr.Zero, IntPtr.Zero);
            if (command == OpenCommand) Open();
            else if (command == QuitCommand) quit();
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    private void Open()
    {
        // 아이콘을 누른 덕에 이 프로세스가 창을 앞으로 낼 수 있다. 띄울 설정 앱에 넘긴다.
        AllowSetForegroundWindow(-1);
        open();
    }

    /// <summary>덱 모양: 둥근 틀 안에 키 3×2. 16px 에서 화소에 맞고, 더 크면 그만큼 키운다.</summary>
    private static IntPtr DrawIcon()
    {
        var size = GetSystemMetrics(SmCxSmIcon);
        var light = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is 1;
        var ink = light ? Brushes.Black : Brushes.White;
        var u = size / 16.0;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRoundedRectangle(null, new Pen(ink, u), new Rect(1.5 * u, 2.5 * u, 13 * u, 10 * u), 2 * u, 2 * u);
            for (var row = 0; row < 2; row++)
                for (var column = 0; column < 3; column++)
                    dc.DrawRoundedRectangle(ink, null, new Rect((4 + 3 * column) * u, (5 + 3 * row) * u, 2 * u, 2 * u), 0.4 * u, 0.4 * u);
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        var png = stream.ToArray();
        // 아이콘 리소스로 PNG 를 그대로 받는다
        return CreateIconFromResourceEx(png, png.Length, true, 0x00030000, size, size, 0);
    }

    private const int NimAdd = 0, NimModify = 1, NimDelete = 2, NimSetVersion = 4;
    private const int NifMessage = 0x1, NifIcon = 0x2, NifTip = 0x4, NifShowTip = 0x80;
    private const int NinSelect = 0x400, NinKeySelect = 0x401, WmContextMenu = 0x7B, WmSettingChange = 0x1A;
    private const int MfString = 0, MfSeparator = 0x800;
    private const int TpmRightButton = 0x2, TpmRightAlign = 0x8, TpmBottomAlign = 0x20, TpmReturnCmd = 0x100;
    private const int SmCxSmIcon = 49, SmMenuDropAlignment = 40;

    /// <summary>NOTIFYICONDATAW</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(int message, ref NotifyIconData data);

    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", EntryPoint = "AppendMenuW", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenu(IntPtr menu, int flags, int id, string? text);

    [DllImport("user32.dll")]
    private static extern bool SetMenuDefaultItem(IntPtr menu, int item, int byPosition);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenuEx(IntPtr menu, int flags, int x, int y, IntPtr window, IntPtr parameters);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern IntPtr CreateIconFromResourceEx(byte[] bits, int size, bool icon, int version, int width, int height, int flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}
