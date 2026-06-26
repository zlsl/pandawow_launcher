namespace PandaWOW.Launcher.Updates;

internal static class SafeGamePath
{
    public static string Resolve(string rootDirectory, string manifestPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(manifestPath);

        if (Path.IsPathRooted(manifestPath))
        {
            throw new InvalidDataException(
                $"Абсолютный путь запрещён в manifest: {manifestPath}");
        }

        var root = Path.GetFullPath(rootDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var normalizedRelative = manifestPath
            .Replace('\\', Path.DirectorySeparatorChar)
            .Replace('/', Path.DirectorySeparatorChar);
        var result = Path.GetFullPath(Path.Combine(root, normalizedRelative));

        if (!result.StartsWith(root, PathComparison))
        {
            throw new InvalidDataException(
                $"Путь выходит за каталог игры: {manifestPath}");
        }

        RejectExistingSymbolicLinks(root, result, manifestPath);
        return result;
    }

    private static void RejectExistingSymbolicLinks(
        string root,
        string result,
        string manifestPath)
    {
        var relative = Path.GetRelativePath(root, result);
        var current = root;
        foreach (var segment in relative.Split(
                     [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                     StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            if (!File.Exists(current) && !Directory.Exists(current))
            {
                continue;
            }

            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidDataException(
                    $"Символическая ссылка запрещена в пути manifest: {manifestPath}");
            }
        }
    }

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
}
