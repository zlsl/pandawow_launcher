using System.Windows.Input;
using Avalonia.Controls;
using PandaWOW.Launcher.Localization;

namespace PandaWOW.Launcher.ViewModels;

public sealed class LoginDialogViewModel : ViewModelBase
{
    private readonly LauncherText _text;
    private string _login = string.Empty;
    private string _password = string.Empty;
    private string _errorMessage = string.Empty;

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

        Close(new LoginDialogResult(Login.Trim(), Password));
    }

    private void Close(LoginDialogResult? result) => Dialog?.Close(result);
}
