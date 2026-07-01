namespace PandaWOW.Launcher.Configuration;

public interface ILauncherConfigurationStore
{
    string FilePath { get; }

    LauncherConfiguration Current { get; }

    void LoadOrCreate();

    Task UpdateAsync(
        Action<LauncherConfiguration> update,
        CancellationToken cancellationToken = default);
}
