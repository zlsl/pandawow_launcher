namespace PandaWOW.Launcher.Updates;

internal static class LauncherUpdateFileOperations
{
    private const int MaxAttempts = 20;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(250);

    public static void Delete(string path) =>
        Execute(() => File.Delete(path));

    public static void Move(string sourcePath, string destinationPath, bool overwrite = false) =>
        Execute(() => File.Move(sourcePath, destinationPath, overwrite));

    public static void Copy(string sourcePath, string destinationPath, bool overwrite) =>
        Execute(() => File.Copy(sourcePath, destinationPath, overwrite));

    public static async Task MoveAsync(
        string sourcePath,
        string destinationPath,
        bool overwrite,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                File.Move(sourcePath, destinationPath, overwrite);
                return;
            }
            catch (IOException error) when (
                attempt < MaxAttempts && IsSharingViolation(error))
            {
                await Task.Delay(RetryDelay, cancellationToken);
            }
        }
    }

    private static void Execute(Action operation)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                operation();
                return;
            }
            catch (IOException error) when (
                attempt < MaxAttempts && IsSharingViolation(error))
            {
                Thread.Sleep(RetryDelay);
            }
        }
    }

    private static bool IsSharingViolation(IOException error)
    {
        const int sharingViolation = 32;
        const int lockViolation = 33;
        var nativeError = error.HResult & 0xFFFF;
        return nativeError is sharingViolation or lockViolation;
    }
}
