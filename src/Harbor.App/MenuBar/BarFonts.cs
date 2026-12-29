using System.Windows.Media;

namespace Harbor.App.MenuBar;

/// <summary>Typography shared by the code-built menu bar popups.</summary>
public static class BarFonts
{
    /// <summary>Inter (embedded) with the Windows 11 UI font as fallback.</summary>
    public static readonly FontFamily Ui = new("pack://application:,,,/Assets/Fonts/#Inter, Segoe UI Variable Text, Segoe UI");
}
