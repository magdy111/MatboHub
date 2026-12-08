using System;
using System.Runtime.InteropServices;

namespace MatboHub.Services;

/// <summary>
/// The shell's own picture for a file, without Windows.Storage: SHGetFileInfo hands back an HICON,
/// this reads its pixels out through GDI and gives the caller straight BGRA. Windows.Storage on
/// the UI thread is what took the Hub down at startup (a stowed exception, 0xC000027B, inside
/// StorageFile.GetFileFromPathAsync), so nothing here goes near it.
/// Every step is guarded: a failure is a null, never an exception and never a dead process.
/// </summary>
internal static class ShellIcon
{
    private const uint ShgfiIcon = 0x00000100;
    private const uint ShgfiLargeIcon = 0x00000000;
    private const uint BiRgb = 0;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        [MarshalAs(UnmanagedType.Bool)] public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bitmap
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref ShFileInfo psfi, uint cbFileInfo, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetIconInfo(IntPtr hIcon, out IconInfo piconinfo);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int GetObject(IntPtr hgdiobj, int cbBuffer, ref Bitmap lpvObject);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint cLines, byte[] lpvBits, ref BitmapInfoHeader lpbmi, uint usage);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr ho);

    /// <summary>
    /// The pixels of the shell's icon for a file or shortcut, top down, BGRA, or null when the
    /// shell has nothing to give. Runs off the UI thread: this is a shell call and it can take
    /// its time.
    /// </summary>
    public static (int Width, int Height, byte[] Bgra)? Pixels(string path)
    {
        var hIcon = IntPtr.Zero;
        var mask = IntPtr.Zero;
        var colour = IntPtr.Zero;
        try
        {
            var info = new ShFileInfo();
            var asked = SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), ShgfiIcon | ShgfiLargeIcon);
            if (asked == IntPtr.Zero || info.hIcon == IntPtr.Zero)
            {
                Log.Warn($"Icon: the shell had no icon for {System.IO.Path.GetFileName(path)}");
                return null;
            }

            hIcon = info.hIcon;

            if (!GetIconInfo(hIcon, out var parts) || parts.hbmColor == IntPtr.Zero)
            {
                Log.Warn($"Icon: the shell icon for {System.IO.Path.GetFileName(path)} carries no colour bitmap");
                return null;
            }

            mask = parts.hbmMask;
            colour = parts.hbmColor;

            var size = new Bitmap();
            if (GetObject(colour, Marshal.SizeOf<Bitmap>(), ref size) == 0) return null;
            if (size.bmWidth <= 0 || size.bmHeight <= 0 || size.bmWidth > 512 || size.bmHeight > 512) return null;

            var header = new BitmapInfoHeader
            {
                biSize = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                biWidth = size.bmWidth,
                // Negative, so the rows come back top down, the order a picture wants them in.
                biHeight = -size.bmHeight,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = BiRgb,
                biSizeImage = (uint)(size.bmWidth * size.bmHeight * 4)
            };

            var pixels = new byte[size.bmWidth * size.bmHeight * 4];
            var dc = CreateCompatibleDC(IntPtr.Zero);
            if (dc == IntPtr.Zero) return null;
            try
            {
                if (GetDIBits(dc, colour, 0, (uint)size.bmHeight, pixels, ref header, 0) == 0) return null;
            }
            finally
            {
                DeleteDC(dc);
            }

            // An icon whose bitmap came back with no alpha at all would draw as nothing: an
            // invisible card is worse than the letter, so it is made opaque instead.
            var anyAlpha = false;
            for (var i = 3; i < pixels.Length; i += 4)
            {
                if (pixels[i] != 0) { anyAlpha = true; break; }
            }
            if (!anyAlpha)
            {
                for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            }

            return (size.bmWidth, size.bmHeight, pixels);
        }
        catch (Exception ex)
        {
            Log.Warn($"Icon: the shell icon for {System.IO.Path.GetFileName(path)} could not be read ({ex.Message})");
            return null;
        }
        finally
        {
            if (colour != IntPtr.Zero) DeleteObject(colour);
            if (mask != IntPtr.Zero) DeleteObject(mask);
            if (hIcon != IntPtr.Zero) DestroyIcon(hIcon);
        }
    }
}
