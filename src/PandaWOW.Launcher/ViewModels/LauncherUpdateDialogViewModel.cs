using System.Windows.Input;
using Avalonia.Controls;
using PandaWOW.Launcher.Localization;

namespace PandaWOW.Launcher.ViewModels;

public enum LauncherUpdateDialogResult
{
    Update,
    Skip
}

public sealed class LauncherUpdateDialogViewModel
{
    public LauncherUpdateDialogViewModel(
        LauncherText text,
        string version,
        string description)
    {
        Text = text;
        Version = version;
        Description = string.IsNullOrWhiteSpace(description)
            ? text.LauncherUpdateNoDescription
            : description;
        UpdateCommand = new RelayCommand(_ =>
            Dialog?.Close(LauncherUpdateDialogResult.Update));
        SkipCommand = new RelayCommand(_ =>
            Dialog?.Close(LauncherUpdateDialogResult.Skip));
    }

    public LauncherText Text { get; }
    public string Version { get; }
    public string Description { get; }
    public string Prompt => string.Format(Text.LauncherUpdatePrompt, Version);
    public Window? Dialog { get; set; }
    public ICommand UpdateCommand { get; }
    public ICommand SkipCommand { get; }
}
