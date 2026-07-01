namespace PandaWOW.Launcher.ViewModels;

public sealed class AddonItemViewModel : ViewModelBase
{
    private readonly Func<string, bool, Task> _onEnabledChangedAsync;
    private bool _isEnabled;
    private bool _isUpdating;
    private bool _canToggle = true;

    public AddonItemViewModel(
        string id,
        string title,
        string description,
        bool isEnabled,
        Func<string, bool, Task> onEnabledChangedAsync)
    {
        Id = id;
        Title = title;
        Description = description;
        _isEnabled = isEnabled;
        _onEnabledChangedAsync = onEnabledChangedAsync;
    }

    public string Id { get; }

    public string Title { get; }

    public string Description { get; }

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (_isUpdating || !CanToggle || _isEnabled == value)
            {
                return;
            }

            var previous = _isEnabled;
            if (!SetProperty(ref _isEnabled, value))
            {
                return;
            }

            _ = ApplyEnabledChangeAsync(previous, value);
        }
    }

    public bool CanToggle
    {
        get => _canToggle;
        set => SetProperty(ref _canToggle, value);
    }

    internal void SetEnabledSilently(bool enabled)
    {
        _isUpdating = true;
        SetProperty(ref _isEnabled, enabled);
        _isUpdating = false;
    }

    private async Task ApplyEnabledChangeAsync(bool previous, bool value)
    {
        try
        {
            await _onEnabledChangedAsync(Id, value);
        }
        catch (Exception)
        {
            _isUpdating = true;
            SetProperty(ref _isEnabled, previous);
            _isUpdating = false;
            throw;
        }
    }
}
