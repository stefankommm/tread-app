using System.Globalization;

namespace Tread.App;

/// <summary>Warnings, errors and the app's own messages, appended to <c>tread.log</c> in the data folder: the app
/// in the menu bar has no console to show them. Started anew when it passes 5 MB (the old one is kept as .old).
/// Owner-only (0600), like the database: it names the devices and holds a few step counts and phone addresses.</summary>
internal sealed class FileLog(string path) : ILoggerProvider
{
    public const string FileName = "tread.log";
    private const long MaxBytes = 5 * 1024 * 1024;
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private readonly Lock gate = new();
    // A log left by an earlier version may be readable by others: made owner-only at the first write.
    private bool secured;

    public ILogger CreateLogger(string categoryName) => new Writer(this, categoryName);

    public void Dispose() { }

    private void Write(string line)
    {
        lock (gate)
        {
            // A log that cannot be written must not stop the app: whatever goes wrong here stays here, or it would be
            // thrown into whoever was logging (the recorder, a Bluetooth callback).
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes) File.Move(path, path + ".old", overwrite: true);
            }
            catch (Exception)
            {
                // Not started anew this time: the line still goes into the log there is.
            }
            try
            {
                var append = new FileStreamOptions { Mode = FileMode.Append, Access = FileAccess.Write, Share = FileShare.ReadWrite };
                if (!OperatingSystem.IsWindows())
                {
                    append.UnixCreateMode = OwnerOnly;
                    if (!secured && File.Exists(path)) File.SetUnixFileMode(path, OwnerOnly);
                }
                secured = true;
                using var file = new StreamWriter(new FileStream(path, append));
                file.Write(line + Environment.NewLine);
            }
            catch (Exception)
            {
                // The line is lost; the app goes on.
            }
        }
    }

    private sealed class Writer(FileLog owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel level) =>
            level >= LogLevel.Warning || (level >= LogLevel.Information && category.StartsWith("Tread", StringComparison.Ordinal));

        public void Log<TState>(LogLevel level, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(level)) return;
            var text = $"{DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)} {level,-11} {category}: {formatter(state, exception)}";
            owner.Write(exception is null ? text : text + Environment.NewLine + exception);
        }
    }
}
