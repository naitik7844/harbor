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
