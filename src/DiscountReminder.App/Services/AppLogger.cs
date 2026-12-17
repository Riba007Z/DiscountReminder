using System.IO;

namespace DiscountReminder.App.Services;

public static class AppLogger
{
    private static readonly object Sync = new();

    public static string LogsDirectory =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DiscountReminder",
            "logs");

    public static string LogFilePath => Path.Combine(LogsDirectory, "app.log");

    public static void Info(string message) => Write("INFO", message);

    public static void Error(string context, Exception? ex)
    {
        var details = ex is null ? context : $"{context}: {ex}";
        Write("ERROR", details);
    }

    private static void Write(string level, string message)
    {
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(LogsDirectory);
                if (File.Exists(LogFilePath) && new FileInfo(LogFilePath).Length > 1_000_000)
                {
                    var prev = Path.Combine(LogsDirectory, "app.prev.log");
                    if (File.Exists(prev)) File.Delete(prev);
                    File.Move(LogFilePath, prev);
                }

                var line = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] [{level}] {message}{Environment.NewLine}";
                File.AppendAllText(LogFilePath, line);
            }
        }
        catch
        {
            // Never throw from logger
        }
    }
}
