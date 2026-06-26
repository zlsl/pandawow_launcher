using System.Windows.Input;
using Avalonia.Media;
using PandaWOW.Launcher.Models;

namespace PandaWOW.Launcher.ViewModels;

public sealed class WebAccountWindowViewModel : ViewModelBase
{
    private readonly Func<Task<WebAccountMainInfo?>> _switchRealmAsync;
    private WebAccountMainInfo _info;
    private bool _isBusy;
    private string _errorText = string.Empty;

    public WebAccountWindowViewModel(
        WebAccountMainInfo info,
        Func<Task<WebAccountMainInfo?>> switchRealmAsync)
    {
        _info = info;
        _switchRealmAsync = switchRealmAsync;
        ChangeRealmCommand = new AsyncRelayCommand(
            ChangeRealmAsync,
            () => !IsBusy);
    }

    public ICommand ChangeRealmCommand { get; }

    public string Realm => _info.Realm;
    public string Email => _info.Email;
    public string Phone => _info.Phone;
    public string GoldBalance => _info.GoldBalance;
    public string SilverBalance => _info.SilverBalance;
    public string LastLogin => _info.LastLogin;
    public string LastIp => _info.LastIp;
    public string TwoFactorAuthentication => _info.TwoFactorAuthentication;
    public string PremiumAccount => _info.PremiumAccount;
    public string PremiumTransmogrification => _info.PremiumTransmogrification;
    public string Banned => _info.Banned;
    public string Muted => _info.Muted;
    public IReadOnlyList<WebAccountCharacter> Characters =>
        _info.Characters ?? [];
    public bool HasCharacters => Characters.Count > 0;
    public bool HasNoCharacters => !HasCharacters;
    public string TwoFactorDisplay => IsInactive(TwoFactorAuthentication)
        ? "Не активно"
        : "Активно";
    public string PremiumDisplay => IsInactive(PremiumAccount) ? "Нет" : "Активен";
    public string TransmogrificationDisplay =>
        IsInactive(PremiumTransmogrification) ? "Нет" : "Активна";
    public string BannedDisplay => IsInactive(Banned) ? "Нет" : "Да";
    public string MutedDisplay => IsInactive(Muted) ? "Нет" : "Да";

    public IBrush TwoFactorStatusBrush =>
        IsInactive(TwoFactorAuthentication) ? NeutralStatusBrush : PositiveStatusBrush;
    public IBrush PremiumStatusBrush =>
        IsInactive(PremiumAccount) ? NeutralStatusBrush : PositiveStatusBrush;
    public IBrush TransmogrificationStatusBrush =>
        IsInactive(PremiumTransmogrification) ? NeutralStatusBrush : PositiveStatusBrush;
    public IBrush BannedStatusBrush =>
        IsInactive(Banned) ? NeutralStatusBrush : NegativeStatusBrush;
    public IBrush MutedStatusBrush =>
        IsInactive(Muted) ? NeutralStatusBrush : NegativeStatusBrush;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value)
                && ChangeRealmCommand is AsyncRelayCommand command)
            {
                command.NotifyCanExecuteChanged();
            }
        }
    }

    public string ErrorText
    {
        get => _errorText;
        private set
        {
            if (SetProperty(ref _errorText, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorText);

    public void Update(WebAccountMainInfo info)
    {
        _info = info;
        OnPropertyChanged(nameof(Realm));
        OnPropertyChanged(nameof(Email));
        OnPropertyChanged(nameof(Phone));
        OnPropertyChanged(nameof(GoldBalance));
        OnPropertyChanged(nameof(SilverBalance));
        OnPropertyChanged(nameof(LastLogin));
        OnPropertyChanged(nameof(LastIp));
        OnPropertyChanged(nameof(TwoFactorAuthentication));
        OnPropertyChanged(nameof(PremiumAccount));
        OnPropertyChanged(nameof(PremiumTransmogrification));
        OnPropertyChanged(nameof(Banned));
        OnPropertyChanged(nameof(Muted));
        OnPropertyChanged(nameof(Characters));
        OnPropertyChanged(nameof(HasCharacters));
        OnPropertyChanged(nameof(HasNoCharacters));
        OnPropertyChanged(nameof(TwoFactorDisplay));
        OnPropertyChanged(nameof(PremiumDisplay));
        OnPropertyChanged(nameof(TransmogrificationDisplay));
        OnPropertyChanged(nameof(BannedDisplay));
        OnPropertyChanged(nameof(MutedDisplay));
        OnPropertyChanged(nameof(TwoFactorStatusBrush));
        OnPropertyChanged(nameof(PremiumStatusBrush));
        OnPropertyChanged(nameof(TransmogrificationStatusBrush));
        OnPropertyChanged(nameof(BannedStatusBrush));
        OnPropertyChanged(nameof(MutedStatusBrush));
    }

    private async Task ChangeRealmAsync()
    {
        IsBusy = true;
        ErrorText = string.Empty;
        try
        {
            var info = await _switchRealmAsync();
            if (info is not null)
            {
                Update(info);
            }
        }
        catch (Exception error)
        {
            ErrorText = error.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static readonly IBrush NeutralStatusBrush =
        new SolidColorBrush(Color.Parse("#8490A2"));
    private static readonly IBrush PositiveStatusBrush =
        new SolidColorBrush(Color.Parse("#63C995"));
    private static readonly IBrush NegativeStatusBrush =
        new SolidColorBrush(Color.Parse("#F06D78"));

    private static bool IsInactive(string value)
    {
        var normalized = value.Trim();
        return string.IsNullOrWhiteSpace(normalized)
               || normalized.Equals("Нет", StringComparison.OrdinalIgnoreCase)
               || normalized.Equals(
                   "Не активировано",
                   StringComparison.OrdinalIgnoreCase)
               || normalized.Equals(
                   "Не активна",
                   StringComparison.OrdinalIgnoreCase)
               || normalized.Equals(
                   "Не активен",
                   StringComparison.OrdinalIgnoreCase);
    }
}
