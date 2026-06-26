using Avalonia.Controls;
using PandaWOW.Launcher.Bridge;
using PandaWOW.Launcher.Diagnostics;
using PandaWOW.Launcher.Reforge;
using PandaWOW.Launcher.ViewModels;
using PandaWOW.Launcher.Views;

namespace PandaWOW.Launcher.Services;

public sealed class ReforgeWindowService
{
  private readonly ItemIconService _itemIconService;
  private readonly ReforgeCustomPresetStore _customPresetStore;
  private ReforgeWindow? _window;

  public ReforgeWindowService(ItemIconService itemIconService, string configurationDirectory)
  {
    _itemIconService = itemIconService;
    _customPresetStore = new ReforgeCustomPresetStore(
      Path.Combine(configurationDirectory, "reforge-custom-presets.json"));
  }

  public void Show(Window owner, BridgeCharacterDetail character)
  {
    try
    {
      if (_window is not null)
      {
        _window.Close();
      }

      _customPresetStore.Load();
      var viewModel = new ReforgeWindowViewModel(
        character,
        _itemIconService,
        _customPresetStore);
      _window = new ReforgeWindow { DataContext = viewModel };
      _window.Closed += (_, _) => _window = null;
      _window.Show(owner);
    }
    catch (Exception error)
    {
      LauncherLog.Error("Reforge", "Could not open reforge window.", error);
      _ = NotesDialogService.ShowWarningAsync(
        owner,
        "Не удалось открыть окно перековки. Подробности записаны в журнал.");
    }
  }
}
