using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace TFDeck.WinSystem;

/// <summary>셸 항목(<c>shell:AppsFolder\…</c>, exe·lnk 경로)의 아이콘과 이름. STA 에서 부른다.</summary>
internal static class Shell
{
    private const int IconOnly = 0x4; // SIIGBF_ICONONLY
    private const int NormalDisplay = 0; // SIGDN_NORMALDISPLAY

    /// <summary>[size]×[size] 아이콘. 항목이 없으면 null</summary>
    public static BitmapSource? Icon(string target, int size)
    {
        if (Item<IShellItemImageFactory>(target) is not { } factory) return null;
        try
        {
            if (factory.GetImage(new NativeSize { Width = size, Height = size }, IconOnly, out var bitmap) != 0) return null;
            try
            {
                return Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            }
            finally
            {
                DeleteObject(bitmap);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(factory);
        }
    }

    /// <summary>탐색기에 보이는 이름. 항목이 없으면 null</summary>
    public static string? DisplayName(string target)
    {
        if (Item<IShellItem>(target) is not { } item) return null;
        try
        {
            return item.GetDisplayName(NormalDisplay, out var name) == 0 ? name : null;
        }
        finally
        {
            Marshal.ReleaseComObject(item);
        }
    }

    private static T? Item<T>(string target) where T : class =>
        SHCreateItemFromParsingName(target, IntPtr.Zero, typeof(T).GUID, out var item) == 0 ? (T)item : null;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(
        string path, IntPtr context, [MarshalAs(UnmanagedType.LPStruct)] Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object item);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public int Width;
        public int Height;
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler();
        void GetParent();
        [PreserveSig] int GetDisplayName(int form, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    }

    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(NativeSize size, int flags, out IntPtr bitmap);
    }
}
