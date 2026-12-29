using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Harbor.App.MenuBar;
using Harbor.App.Services;
using Microsoft.Win32;

namespace Harbor.App.Dialogs;

/// <summary>"About This PC": Harbor's version next to the real Windows edition, version and build.</summary>
internal sealed class AboutDialog : HarborDialog
{
    private AboutDialog(ThemeService theme)
        : base(theme, "About This PC", 408)
    {
        var palette = theme.Palette;
        var root = new StackPanel();

        var header = new StackPanel { Orientation = Orientation.Horizontal };
        var badge = new Border
        {
            Width = 52,
            Height = 52,
            CornerRadius = new CornerRadius(13),
            Background = palette.Accent,
            Child = new TextBlock
            {
                Text = "H",
                FontFamily = BarFonts.Ui,
                FontSize = 28,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        var titles = new StackPanel
        {
            Margin = new Thickness(14, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        titles.Children.Add(new TextBlock
        {
            Text = "Harbor",
            FontFamily = BarFonts.Ui,
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Foreground = palette.TextPrimary,
        });
        titles.Children.Add(new TextBlock
        {
            Text = "Version " + VersionText(),
            FontFamily = BarFonts.Ui,
            FontSize = 12.5,
            Foreground = palette.TextSecondary,
            Margin = new Thickness(0, 2, 0, 0),
        });
        header.Children.Add(badge);
        header.Children.Add(titles);
        root.Children.Add(header);

        root.Children.Add(MakeBody(
            "A macOS-style dock, menu bar and Launchpad for Windows 11. Free and open source under the MIT licence.",
            topMargin: 16));

        root.Children.Add(new Border
        {
            Height = 1,
            Background = palette.PopupSeparator,
            Margin = new Thickness(0, 16, 0, 12),
        });

        root.Children.Add(InfoRow("Windows", WindowsText(), palette));
        root.Children.Add(InfoRow("Runtime", RuntimeInformation.FrameworkDescription, palette));

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 20, 0, 0),
        };
        var ok = MakeButton("OK", primary: true, destructive: false, isDefault: true, isCancel: true);
        ok.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(ok);
        root.Children.Add(buttons);

        Card.Child = root;
        FocusOnLoad(this, ok);
    }

    public static void Show(ThemeService theme)
    {
        var dialog = new AboutDialog(theme);
        dialog.ShowModal();
    }

    internal static string VersionText()
    {
        var assembly = typeof(AboutDialog).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            var plus = informational.IndexOf('+');
            return plus >= 0 ? informational[..plus] : informational;
        }

        return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }

    internal static string WindowsText()
    {
        var version = Environment.OSVersion.Version;
        var product = "";
        var display = "";
        var ubr = 0;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            if (key is not null)
            {
                product = key.GetValue("ProductName") as string ?? "";
                display = key.GetValue("DisplayVersion") as string ?? "";
                if (key.GetValue("UBR") is int update)
                {
                    ubr = update;
                }
            }
        }
        catch (Exception)
        {
        }

        // Windows 11 still reports "Windows 10 ..." as ProductName on some builds; trust the build number.
        var name = version.Build >= 22000 ? "Windows 11" : "Windows 10";
        var edition = "";
        if (product.StartsWith("Windows", StringComparison.OrdinalIgnoreCase))
        {
            var first = product.IndexOf(' ');
            var second = first >= 0 ? product.IndexOf(' ', first + 1) : -1;
            if (second > 0)
            {
                edition = product[(second + 1)..].Trim();
            }
        }

        var builder = new StringBuilder(name);
        if (edition.Length > 0)
        {
            builder.Append(' ').Append(edition);
        }

        if (display.Length > 0)
        {
            builder.Append(" · Version ").Append(display);
        }

        builder.Append(" · Build ").Append(version.Major).Append('.').Append(version.Minor).Append('.').Append(version.Build);
        if (ubr > 0)
        {
            builder.Append('.').Append(ubr);
        }

        return builder.ToString();
    }

    private static Grid InfoRow(string label, string value, ThemePalette palette)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var left = new TextBlock
        {
            Text = label,
            FontFamily = BarFonts.Ui,
            FontSize = 12.5,
            Foreground = palette.PopupMuted,
        };
        var right = new TextBlock
        {
            Text = value,
            FontFamily = BarFonts.Ui,
            FontSize = 12.5,
            Foreground = palette.TextPrimary,
            TextWrapping = TextWrapping.Wrap,
        };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }
}
