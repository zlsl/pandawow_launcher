using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace PandaWOW.Launcher.Views;

public sealed partial class ReforgeWindow : Window
{
  public ReforgeWindow()
  {
    InitializeComponent();
  }

  private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}
