using System.Windows;
using System.Windows.Controls;
using Harbor.App.Services;

namespace Harbor.App.Dialogs;

/// <summary>A small confirmation card for destructive menu bar actions (restart, shut down, sign out).</summary>
internal sealed class ConfirmDialog : HarborDialog
{
    private ConfirmDialog(ThemeService theme, string title, string message, string confirmLabel, bool destructive)
        : base(theme, title, 360)
    {
        var root = new StackPanel();
        root.Children.Add(MakeTitle(title));
        root.Children.Add(MakeBody(message));

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 20, 0, 0),
        };
        // Destructive choices never sit under Enter: Enter and Escape both cancel, the red button
        // must be clicked on purpose.
        EnterConfirms = false;
        var cancel = MakeButton("Cancel", primary: false, destructive: false, isDefault: true, isCancel: true);
        cancel.Click += (_, _) => DialogResult = false;
        var confirm = MakeButton(confirmLabel, primary: true, destructive);
        confirm.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(cancel);
        buttons.Children.Add(confirm);
        root.Children.Add(buttons);

        Card.Child = root;
        FocusOnLoad(this, cancel);
    }

    public static bool Ask(ThemeService theme, string title, string message, string confirmLabel, bool destructive = false)
    {
        var dialog = new ConfirmDialog(theme, title, message, confirmLabel, destructive);
        return dialog.ShowModal() == true;
    }
}
