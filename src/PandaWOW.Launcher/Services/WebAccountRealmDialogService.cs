using Avalonia.Controls;
using PandaWOW.Launcher.Models;
using PandaWOW.Launcher.Views;

namespace PandaWOW.Launcher.Services;

public sealed class WebAccountRealmDialogService
{
    public Task<WebAccountRealm?> ShowAsync(Window owner)
    {
        var dialog = new WebAccountRealmDialog();
        return dialog.ShowDialog<WebAccountRealm?>(owner);
    }
}
