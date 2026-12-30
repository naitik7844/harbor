using System.Runtime.InteropServices;

namespace Harbor.App.Interop;

/// <summary>
/// DWM live window thumbnails (<c>dwmapi.dll</c>): draw a running window's real-time content into
/// a rectangle of one of Harbor's own windows. The destination window must not be layered.
/// </summary>
internal static class DwmThumbnailNative
{
    public const int DwmTnpRectDestination = 0x00000001;
    public const int DwmTnpRectSource = 0x00000002;
    public const int DwmTnpOpacity = 0x00000004;
    public const int DwmTnpVisible = 0x00000008;
    public const int DwmTnpSourceClientAreaOnly = 0x00000010;

    [StructLayout(LayoutKind.Sequential)]
    public struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NativeSize
    {
        public int Width;
        public int Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ThumbnailProperties
    {
        public int Flags;
        public NativeRect Destination;
        public NativeRect Source;
        public byte Opacity;
        public int Visible;
        public int SourceClientAreaOnly;
    }

    [DllImport("dwmapi.dll")]
    public static extern int DwmRegisterThumbnail(nint hwndDestination, nint hwndSource, out nint thumbnailId);

    [DllImport("dwmapi.dll")]
    public static extern int DwmUnregisterThumbnail(nint thumbnailId);

    [DllImport("dwmapi.dll")]
    public static extern int DwmUpdateThumbnailProperties(nint thumbnailId, ref ThumbnailProperties properties);

    [DllImport("dwmapi.dll")]
    public static extern int DwmQueryThumbnailSourceSize(nint thumbnailId, out NativeSize size);
}
