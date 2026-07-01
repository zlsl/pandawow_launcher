using System.Diagnostics;
using System.Text;

namespace PandaWOW.Launcher.Diagnostics;

public static class LauncherLog
{
    private static readonly object Sync = new();
    private static string? _filePath;

    internal static void ConfigureFile(string path)
    {
        lock (Sync)
        {
            _filePath = Path.GetFullPath(path);
        }
    }

    public static void Info(string area, string message) =>
        Write("INFO", area, message);

    public static void Warning(string area, string message) =>
        Write("WARN", area, message);

    public static void Error(string area, string message, Exception? exception = null)
    {
        var detail = exception is null
            ? message
            : message + Environment.NewLine + FormatException(exception);
        Write("ERROR", area, detail);
    }

    public static string FormatException(Exception exception)
    {
        var builder = new StringBuilder();
        AppendException(builder, exception, 0);
        return builder.ToString().TrimEnd();
    }

    public static string FormatReasonChain(Exception exception)
    {
        var reasons = new List<string>();
        CollectReasons(exception, reasons);
        return string.Join(" → ", reasons.Distinct(StringComparer.Ordinal));
    }

    public static string SafeUri(Uri uri)
    {
        if (string.IsNullOrEmpty(uri.Query))
        {
            return uri.AbsoluteUri;
        }

        return uri.GetLeftPart(UriPartial.Path) + "?<query hidden>";
    }

    private static void Write(string level, string area, string message)
    {
        var line =
            $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}] "
            + $"[{level}] [{area}] [thread:{Environment.CurrentManagedThreadId}] "
            + message;

        lock (Sync)
        {
            Console.Error.WriteLine(line);
            Trace.WriteLine(line);
            if (_filePath is not null)
            {
                try
                {
                    Directory.CreateDirectory(
                        Path.GetDirectoryName(_filePath)
                        ?? throw new InvalidOperationException(
                            "Could not determine log directory."));
                    File.AppendAllText(
                        _filePath,
                        line + Environment.NewLine,
                        Encoding.UTF8);
                }
                catch
                {
                    // Diagnostics must not change application behavior.
                }
            }
        }
    }

    private static void AppendException(
        StringBuilder builder,
        Exception exception,
        int depth)
    {
        var indent = new string(' ', depth * 2);
        builder.Append(indent)
            .Append(exception.GetType().FullName)
            .Append(": ")
            .AppendLine(exception.Message);

        if (exception is HttpRequestException httpError
            && httpError.StatusCode is not null)
        {
            builder.Append(indent)
                .Append("HTTP status: ")
                .AppendLine($"{(int)httpError.StatusCode} {httpError.StatusCode}");
        }

        if (exception is AggregateException aggregate)
        {
            for (var index = 0; index < aggregate.InnerExceptions.Count; index++)
            {
                builder.Append(indent)
                    .Append("Attempt ")
                    .Append(index + 1)
                    .AppendLine(":");
                AppendException(builder, aggregate.InnerExceptions[index], depth + 1);
            }
        }
        else if (exception.InnerException is not null)
        {
            builder.Append(indent).AppendLine("Caused by:");
            AppendException(builder, exception.InnerException, depth + 1);
        }

        if (!string.IsNullOrWhiteSpace(exception.StackTrace))
        {
            builder.Append(indent).AppendLine("Stack trace:");
            builder.AppendLine(exception.StackTrace);
        }
    }

    private static void CollectReasons(Exception exception, List<string> reasons)
    {
        reasons.Add(exception.Message);
        if (exception is AggregateException aggregate)
        {
            foreach (var inner in aggregate.InnerExceptions)
            {
                CollectReasons(inner, reasons);
            }
        }
        else if (exception.InnerException is not null)
        {
            CollectReasons(exception.InnerException, reasons);
        }
    }
}
