using System.Text.RegularExpressions;
using System.Windows.Input;
using Avalonia.Controls;
using PandaWOW.Launcher.Localization;

namespace PandaWOW.Launcher.ViewModels;

public sealed partial class LoginDialogViewModel : ViewModelBase
{
    private static readonly Regex EmailFormat = CreateEmailFormatRegex();

    private readonly LauncherText _text;
    private string _login = string.Empty;
    private string _password = string.Empty;
    private string _errorMessage = string.Empty;

    [GeneratedRegex(@"^\S+@\S+\.\S+$", RegexOptions.CultureInvariant)]
    private static partial Regex CreateEmailFormatRegex();

    public LoginDialogViewModel(
        LauncherText text,
        string? existingLogin,
        string? existingPassword)
    {
        _text = text;
        _login = existingLogin ?? string.Empty;
        _password = existingPassword ?? string.Empty;
        OkCommand = new RelayCommand(_ => TrySubmit());
        CancelCommand = new RelayCommand(_ => Close(null));
    }

    public Window? Dialog { get; set; }

    public LauncherText Text => _text;

    public string Login
    {
        get => _login;
        set
        {
            if (SetProperty(ref _login, value))
            {
                ErrorMessage = string.Empty;
            }
        }
    }

    public string Password
    {
        get => _password;
        set
        {
            if (SetProperty(ref _password, value))
            {
                ErrorMessage = string.Empty;
            }
        }
    }

    public string ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(HasErrorMessage));
            }
        }
    }

    public bool HasErrorMessage => !string.IsNullOrWhiteSpace(ErrorMessage);

    public ICommand OkCommand { get; }

    public ICommand CancelCommand { get; }

    private void TrySubmit()
    {
        if (string.IsNullOrWhiteSpace(Login) || string.IsNullOrWhiteSpace(Password))
        {
            ErrorMessage = _text.LoginValidationError;
            return;
        }

        var email = Login.Trim();
        if (!EmailFormat.IsMatch(email))
        {
            ErrorMessage = _text.EmailValidationError;
            return;
        }

        Close(new LoginDialogResult(email, Password));
    }

    private void Close(LoginDialogResult? result) => Dialog?.Close(result);
}
