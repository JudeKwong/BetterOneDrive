using Avalonia.Controls;
using Avalonia.Interactivity;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.UI.Views.Dialogs;

public partial class ConfirmDialog : Window
{
    public ConfirmDialog()
    {
        InitializeComponent();
        GlassWindows.Enable(this);
    }

    public ConfirmDialog(string title, string message, string confirmText, bool destructive)
        : this()
    {
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmText;
        ConfirmButton.Classes.Add(destructive ? "dangerSolid" : "primary");

        if (destructive)
        {
            ConfirmButton.Classes.Remove("primary");
        }
    }

    private void OnConfirmClick(object? sender, RoutedEventArgs e) => Close(true);

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);
}
