using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Harbor.App.Interop;
using Harbor.App.MenuBar;
using Harbor.App.Services;

namespace Harbor.App.Dialogs;

/// <summary>
/// Base for Harbor's own small modal dialogs (About, confirmations): a rounded, themed card
/// with a soft shadow, flat macOS-style buttons and a draggable surface. Escape cancels and
/// Enter confirms through the standard button flags.
/// </summary>
internal abstract class HarborDialog : Window
{
    private const double ShadowMargin = 20;

    protected HarborDialog(ThemeService theme, string title, double cardWidth)
    {
        Theme = theme;
        Title = title;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = true;
        SizeToContent = SizeToContent.Height;
        Width = cardWidth + (2 * ShadowMargin);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        FontFamily = BarFonts.Ui;

        var palette = theme.Palette;
        Card = new Border
        {
            CornerRadius = new CornerRadius(15),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(ShadowMargin),
            Padding = new Thickness(24, 22, 24, 20),
            Background = palette.DialogBackground,
            BorderBrush = palette.PopupBorder,
            Effect = new DropShadowEffect
            {
                BlurRadius = 30,
                ShadowDepth = 8,
                Direction = 270,
                Opacity = palette.Theme == AppTheme.Light ? 0.28 : 0.5,
                Color = Colors.Black,
            },
        };
        Content = Card;

        Card.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 1
                && e.ButtonState == MouseButtonState.Pressed
                && !IsInsideButton(e.OriginalSource as DependencyObject))
            {
                try
                {
                    DragMove();
                }
                catch (InvalidOperationException)
                {
                }
            }
        };
    }

    protected ThemeService Theme { get; }

    protected Border Card { get; }

    /// <summary>What Enter does: true confirms (information dialogs), false cancels (destructive confirmations).</summary>
    protected bool EnterConfirms { get; set; } = true;

    /// <summary>
    /// Show modally and, once closed, hand the foreground back to the app the user was working
    /// in. Without this, Windows would re-activate Harbor's hidden dropdown window, which never
    /// should own the foreground.
    /// </summary>
    public bool? ShowModal()
    {
        var previous = NativeMethods.GetForegroundWindow();
        var result = ShowDialog();
        RestoreForeground(previous);
        return result;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseWith(false);
        }
        else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            CloseWith(EnterConfirms);
        }
    }

    private void CloseWith(bool result)
    {
        try
        {
            DialogResult = result;
        }
        catch (InvalidOperationException)
        {
            Close();
        }
    }

    private static void RestoreForeground(nint previous)
    {
        if (previous == nint.Zero || !NativeMethods.IsWindow(previous) || !NativeMethods.IsWindowVisible(previous))
        {
            return;
        }

        NativeMethods.GetWindowThreadProcessId(previous, out var pid);
        if (pid == (uint)Environment.ProcessId)
        {
            return;
        }

        if (NativeMethods.GetForegroundWindow() != previous)
        {
            ShellLauncher.BringToFront(previous);
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == nint.Zero)
        {
            return;
        }

        // Keep the dialog out of Alt+Tab; it is a transient panel, not a document window.
        var exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, (nint)exStyle);
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        // The menu bar never activates, so make sure the dialog comes to the front and takes focus.
        var hwnd = new WindowInteropHelper(this).Handle;
        Activate();
        if (hwnd != nint.Zero)
        {
            NativeMethods.SetForegroundWindow(hwnd);
        }
    }

    protected static void FocusOnLoad(Window window, UIElement element)
    {
        window.Loaded += (_, _) => element.Focus();
    }

    protected Button MakeButton(string text, bool primary, bool destructive, bool isDefault = false, bool isCancel = false)
    {
        var palette = Theme.Palette;
        return new Button
        {
            Content = text,
            Height = 28,
            MinWidth = 78,
            Padding = new Thickness(14, 0, 14, 0),
            Margin = new Thickness(8, 0, 0, 0),
            FontFamily = BarFonts.Ui,
            FontSize = 13,
            FontWeight = FontWeights.Medium,
            Foreground = primary ? Brushes.White : palette.TextPrimary,
            Background = primary ? (destructive ? palette.Danger : palette.Accent) : palette.Track,
            Cursor = Cursors.Arrow,
            IsDefault = isDefault,
            IsCancel = isCancel,
            FocusVisualStyle = null,
            Template = CreateButtonTemplate(),
        };
    }

    protected TextBlock MakeTitle(string text) => new()
    {
        Text = text,
        FontFamily = BarFonts.Ui,
        FontSize = 15.5,
        FontWeight = FontWeights.SemiBold,
        Foreground = Theme.Palette.TextPrimary,
        TextWrapping = TextWrapping.Wrap,
    };

    protected TextBlock MakeBody(string text, double topMargin = 8) => new()
    {
        Text = text,
        FontFamily = BarFonts.Ui,
        FontSize = 13,
        Foreground = Theme.Palette.TextSecondary,
        TextWrapping = TextWrapping.Wrap,
        LineHeight = 19,
        Margin = new Thickness(0, topMargin, 0, 0),
    };

    private static bool IsInsideButton(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is ButtonBase)
            {
                return true;
            }

            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }

        return false;
    }

    private static ControlTemplate CreateButtonTemplate()
    {
        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        border.SetValue(Border.SnapsToDevicePixelsProperty, true);
        border.SetValue(UIElement.RenderTransformOriginProperty, new Point(0.5, 0.5));

        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        template.VisualTree = border;

        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.86));
        template.Triggers.Add(hover);

        var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(UIElement.OpacityProperty, 0.7));
        template.Triggers.Add(pressed);

        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.4));
        template.Triggers.Add(disabled);

        return template;
    }
}
