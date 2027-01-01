using Avalonia.Controls;
using Avalonia.Interactivity;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.UI.Views.Dialogs;

public partial class MessageDialog : Window
{
    public MessageDialog()
    {
        InitializeComponent();
        GlassWindows.Enable(this);
    }

    public MessageDialog(string title, string message)
        : this()
    {
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
    }

    private void OnOkClick(object? sender, RoutedEventArgs e) => Close();
}
