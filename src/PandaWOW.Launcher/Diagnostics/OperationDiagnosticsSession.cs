using System.Text;

namespace PandaWOW.Launcher.Diagnostics;

public static class OperationDiagnosticsSession
{
    private static readonly AsyncLocal<Session?> Current = new();

    public static bool IsActive => Current.Value is not null;

    public static IDisposable Begin(string operationName)
    {
        var session = new Session(operationName);
        Current.Value = session;
        return new Scope(session);
    }

    public static void Record(string area, string message, Exception? error = null)
    {
        Current.Value?.Add(area, message, error);
    }

    public static string BuildReport(Exception? finalError = null)
    {
        var session = Current.Value;
        var builder = new StringBuilder();
        if (session is not null)
        {
            builder.Append("Операция: ")
                .AppendLine(session.OperationName);
            builder.Append("Время: ")
                .AppendLine(session.StartedAt.ToString("yyyy-MM-dd HH:mm:ss"));
            builder.AppendLine();
            foreach (var entry in session.Entries)
            {
                builder.Append('[')
                    .Append(entry.Area)
                    .Append("] ")
                    .Append(entry.Timestamp.ToString("HH:mm:ss.fff"))
                    .Append(" — ")
                    .AppendLine(entry.Message);
                if (entry.Error is not null)
                {
                    builder.AppendLine(LauncherLog.FormatException(entry.Error));
                    builder.AppendLine();
                }
            }
        }

        if (finalError is not null)
        {
            if (builder.Length > 0)
            {
                builder.AppendLine("Итог:");
            }

            builder.AppendLine(LauncherLog.FormatException(finalError));
        }

        return builder.ToString().TrimEnd();
    }

    private sealed class Scope(Session session) : IDisposable
    {
        public void Dispose()
        {
            if (ReferenceEquals(Current.Value, session))
            {
                Current.Value = null;
            }
        }
    }

    private sealed class Session(string operationName)
    {
        public string OperationName { get; } = operationName;
        public DateTimeOffset StartedAt { get; } = DateTimeOffset.Now;
        public List<Entry> Entries { get; } = [];

        public void Add(string area, string message, Exception? error)
        {
            Entries.Add(new Entry(area, message, error, DateTimeOffset.Now));
        }
    }

    private sealed record Entry(
        string Area,
        string Message,
        Exception? Error,
        DateTimeOffset Timestamp);
}
