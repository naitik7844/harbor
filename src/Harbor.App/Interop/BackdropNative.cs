using System.Runtime.InteropServices;

namespace Harbor.App.Interop;

/// <summary>
/// Undocumented but long-stable user32 composition attributes used for real backdrop blur on
/// layered WPF windows (the same acrylic look as Windows 11 flyouts). Falls back silently when
/// the OS does not support it.
/// </summary>
internal static class BackdropNative
{
    private const int WcaAccentPolicy = 19;
    private const int AccentDisabled = 0;
    private const int AccentEnableAcrylicBlurBehind = 4;
    private const int AccentFlagDrawAllBorders = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public uint GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attrib;
        public nint Data;
        public int SizeOfData;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowCompositionAttribute(nint hwnd, ref WindowCompositionAttributeData data);

    [DllImport("gdi32.dll")]
    private static extern nint CreateRoundRectRgn(int left, int top, int right, int bottom, int widthEllipse, int heightEllipse);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(nint hwnd, nint hRgn, [MarshalAs(UnmanagedType.Bool)] bool redraw);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(nint hObject);

    /// <summary>
    /// Give a window a rounded window region (physical pixels). Used on acrylic popup cards so
    /// the blur is clipped to the rounded outline.
    /// </summary>
    public static bool ApplyRoundedRegion(nint hwnd, int widthPx, int heightPx, int radiusPx)
    {
        if (hwnd == 0 || widthPx <= 0 || heightPx <= 0)
        {
            return false;
        }

        try
        {
            var diameter = Math.Max(2, radiusPx * 2);
            var region = CreateRoundRectRgn(0, 0, widthPx + 1, heightPx + 1, diameter, diameter);
            if (region == 0)
            {
                return false;
            }

            if (SetWindowRgn(hwnd, region, true) == 0)
            {
                DeleteObject(region);
                return false;
            }

            // SetWindowRgn owns the region on success.
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Turns the acrylic blur behind a layered window on or off. <paramref name="abgrTint"/> is
    /// 0xAABBGGRR (alpha controls how much of the blur shows through).
    /// </summary>
    public static bool ApplyAcrylic(nint hwnd, bool enabled, uint abgrTint)
    {
        if (hwnd == 0)
        {
            return false;
        }

        try
        {
            var accent = new AccentPolicy
            {
                AccentState = enabled ? AccentEnableAcrylicBlurBehind : AccentDisabled,
                AccentFlags = enabled ? AccentFlagDrawAllBorders : 0,
                GradientColor = enabled ? abgrTint : 0,
                AnimationId = 0,
            };
            var size = Marshal.SizeOf<AccentPolicy>();
            var pointer = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, pointer, false);
                var data = new WindowCompositionAttributeData
                {
                    Attrib = WcaAccentPolicy,
                    Data = pointer,
                    SizeOfData = size,
                };
                return SetWindowCompositionAttribute(hwnd, ref data) != 0;
            }
            finally
            {
                Marshal.FreeHGlobal(pointer);
            }
        }
        catch (Exception)
        {
            return false;
        }
    }
}
