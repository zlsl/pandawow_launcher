using Avalonia.Controls;
using Avalonia.Interactivity;
using PandaWOW.Launcher.Models;

namespace PandaWOW.Launcher.Views;

public sealed partial class WebAccountRealmDialog : Window
{
    public WebAccountRealmDialog()
    {
        InitializeComponent();
    }

    private void OnX100Click(object? sender, RoutedEventArgs eventArgs) =>
        Close(new WebAccountRealm(10, "PandaWoW x100"));

    private void OnFunClick(object? sender, RoutedEventArgs eventArgs) =>
        Close(new WebAccountRealm(3, "PandaWoW Fun"));
}
