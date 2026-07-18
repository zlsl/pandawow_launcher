using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using PandaWOW.Launcher.ViewModels;

namespace PandaWOW.Launcher.Views;

public sealed partial class CharactersWindow : Window
{
    public CharactersWindow()
    {
        InitializeComponent();
    }

    private void OnWorldChatScrollChanged(object? sender, ScrollChangedEventArgs eventArgs) =>
        LoadOlderChatMessages(
            sender,
            eventArgs,
            viewModel => viewModel.LoadOlderWorldMessages());

    private void OnWhisperChatScrollChanged(object? sender, ScrollChangedEventArgs eventArgs) =>
        LoadOlderChatMessages(
            sender,
            eventArgs,
            viewModel => viewModel.LoadOlderWhisperMessages());

    private void OnSessionChatScrollChanged(object? sender, ScrollChangedEventArgs eventArgs) =>
        LoadOlderChatMessages(
            sender,
            eventArgs,
            viewModel => viewModel.LoadOlderSessionMessages());

    private void LoadOlderChatMessages(
        object? sender,
        ScrollChangedEventArgs eventArgs,
        Func<CharactersWindowViewModel, bool> load)
    {
        if (sender is not ScrollViewer scrollViewer
            || DataContext is not CharactersWindowViewModel viewModel
            || eventArgs.OffsetDelta.Y >= 0
            || scrollViewer.Offset.Y > 48)
        {
            return;
        }

        var oldExtent = scrollViewer.Extent.Height;
        var oldOffset = scrollViewer.Offset;
        if (!load(viewModel))
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            var delta = Math.Max(0, scrollViewer.Extent.Height - oldExtent);
            if (delta > 0)
            {
                scrollViewer.Offset = new Vector(oldOffset.X, oldOffset.Y + delta);
            }
        }, DispatcherPriority.Loaded);
    }
}
