using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.UI.Views.Dialogs;

public partial class TextPromptDialog : Window
{
    public TextPromptDialog()
    {
        InitializeComponent();
        GlassWindows.Enable(this);
    }

    public TextPromptDialog(string title, string message, string initialValue, string placeholder)
        : this()
    {
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
        InputBox.Text = initialValue;
        InputBox.Watermark = placeholder;

        Opened += (_, _) =>
        {
            InputBox.Focus();
            InputBox.SelectAll();
        };

        InputBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Close(InputBox.Text);
                e.Handled = true;
            }
        };
    }

    private void OnOkClick(object? sender, RoutedEventArgs e) => Close(InputBox.Text);

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close((string?)null);
}
