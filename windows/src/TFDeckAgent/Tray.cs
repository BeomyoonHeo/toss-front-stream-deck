using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace TFDeck.Agent;

/// <summary>
/// 알림 영역(작업 표시줄 오른쪽)의 TF Deck 아이콘. 누르면 설정 앱을 열고, 오른쪽 클릭 메뉴에서 TF Deck 을 끝낸다.
/// 일하는 쪽이 띄우므로 백그라운드가 떠 있는 동안만 보인다. 그림은 실행 파일의 앱 아이콘(windows/TFDeck.ico)이다.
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
    private readonly IntPtr icon = LoadIcon();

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
        var data = Data(NifMessage | NifIcon | NifTip | NifShowTip);
        Shell_NotifyIcon(NimAdd, ref data);
        // 클릭은 NIN_SELECT, 오른쪽 클릭은 WM_CONTEXTMENU 로 받는다
        data.uVersion = 4;
        Shell_NotifyIcon(NimSetVersion, ref data);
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

    /// <summary>실행 파일의 앱 아이콘(ApplicationIcon)에서 알림 영역 크기에 맞는 그림을 꺼낸다. 작은 크기용 그림은 icon/make.py 가 따로 그렸다.</summary>
    private static IntPtr LoadIcon() =>
        LoadImage(GetModuleHandle(null), AppIconId, ImageIcon, GetSystemMetrics(SmCxSmIcon), GetSystemMetrics(SmCySmIcon), 0);

    private const int NimAdd = 0, NimDelete = 2, NimSetVersion = 4;
    private const int NifMessage = 0x1, NifIcon = 0x2, NifTip = 0x4, NifShowTip = 0x80;
    private const int NinSelect = 0x400, NinKeySelect = 0x401, WmContextMenu = 0x7B;
    private const int MfString = 0, MfSeparator = 0x800;
    private const int TpmRightButton = 0x2, TpmRightAlign = 0x8, TpmBottomAlign = 0x20, TpmReturnCmd = 0x100;
    private const int SmCxSmIcon = 49, SmCySmIcon = 50, SmMenuDropAlignment = 40;
    /// <summary>SDK 가 ApplicationIcon 을 넣는 아이콘 묶음 번호</summary>
    private static readonly IntPtr AppIconId = 32512;
    private const int ImageIcon = 1;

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

    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);

    [DllImport("user32.dll", EntryPoint = "LoadImageW")]
    private static extern IntPtr LoadImage(IntPtr instance, IntPtr name, int type, int width, int height, int flags);
}
