using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;

namespace PandaWOW.Launcher.Services;

public sealed class OperationLogDialogService
{
    public async Task ShowAsync(Window owner, string title, string report, string copyLabel, string closeLabel)
    {
        var dialog = new Window
        {
            Title = title,
            Width = 720,
            Height = 520,
            MinWidth = 520,
            MinHeight = 360,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = true,
            Background = new SolidColorBrush(Color.Parse("#0B0F17"))
        };

        var textBox = new TextBox
        {
            Text = report,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Consolas,Courier New,monospace"),
            FontSize = 12,
            Background = new SolidColorBrush(Color.Parse("#121722")),
            Foreground = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.Parse("#2CFFFFFF")),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12)
        };

        var copyButton = new Button
        {
            Content = copyLabel,
            MinWidth = 120,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        copyButton.Click += async (_, _) =>
        {
            var clipboard = owner.Clipboard ?? TopLevel.GetTopLevel(dialog)?.Clipboard;
            if (clipboard is not null)
            {
                await clipboard.SetTextAsync(report);
            }
        };

        var closeButton = new Button
        {
            Content = closeLabel,
            MinWidth = 120,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        closeButton.Click += (_, _) => dialog.Close();

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0),
            Children = { copyButton, closeButton }
        };

        dialog.Content = new Grid
        {
            Margin = new Thickness(20),
            RowDefinitions =
            {
                new RowDefinition(GridLength.Star),
                new RowDefinition(GridLength.Auto)
            },
            Children =
            {
                new ScrollViewer
                {
                    HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                    Content = textBox
                },
                buttons
            }
        };
        Grid.SetRow(buttons, 1);

        await dialog.ShowDialog(owner);
    }
}
