using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PandaWOW.Launcher.Services;

public static class NotesDialogService
{
    public static async Task ShowWarningAsync(Window owner, string message)
    {
        var dialog = new Window
        {
            Title = "PandaWOW",
            Width = 520,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            Background = new SolidColorBrush(Color.Parse("#0B0F17"))
        };

        var text = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brushes.White,
            Margin = new Thickness(24, 20, 24, 12)
        };
        var button = new Button
        {
            Content = "Понятно",
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(24, 0, 24, 20),
            MinWidth = 120
        };
        button.Click += (_, _) => dialog.Close();
        dialog.Content = new StackPanel
        {
            Children = { text, button }
        };
        await dialog.ShowDialog(owner);
    }
}
