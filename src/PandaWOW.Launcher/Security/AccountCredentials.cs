using PandaWOW.Launcher.Configuration;

namespace PandaWOW.Launcher.Security;

public static class AccountCredentials
{
    public static bool TryDecrypt(
        LauncherConfiguration configuration,
        CredentialProtector protector,
        out string login,
        out string password)
    {
        login = string.Empty;
        password = string.Empty;

        var selected = configuration.Accounts.FirstOrDefault(account =>
                           account.Id.Equals(
                               configuration.SelectedAccountId,
                               StringComparison.Ordinal))
                       ?? configuration.Accounts.FirstOrDefault();
        var protectedLogin = selected?.Login ?? configuration.AccountLogin;
        var protectedPassword = selected?.Password ?? configuration.AccountPassword;
        if (string.IsNullOrWhiteSpace(protectedLogin)
            || string.IsNullOrWhiteSpace(protectedPassword))
        {
            return false;
        }

        if (!protector.TryUnprotect(protectedLogin, out login)
            || !protector.TryUnprotect(protectedPassword, out password)
            || string.IsNullOrWhiteSpace(login)
            || string.IsNullOrWhiteSpace(password))
        {
            login = string.Empty;
            password = string.Empty;
            return false;
        }

        return true;
    }

    public static bool TryDecrypt(
        LauncherAccountConfiguration account,
        CredentialProtector protector,
        out string login,
        out string password)
    {
        login = string.Empty;
        password = string.Empty;
        return protector.TryUnprotect(account.Login, out login)
               && protector.TryUnprotect(account.Password, out password)
               && !string.IsNullOrWhiteSpace(login)
               && !string.IsNullOrWhiteSpace(password);
    }
}
