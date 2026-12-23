using System.Globalization;

namespace MacShellDemo;

/// <summary>One line per step with the time since start and the thread, to standard output and optionally a file;
/// also the ILogger the library writes its diagnostics to.</summary>
internal sealed class DemoLog(string? path) : ILogger
{
    private readonly Lock _gate = new();
    private readonly DateTime _start = DateTime.UtcNow;

    public void Write(string message)
    {
        var line = string.Create(CultureInfo.InvariantCulture,
            $"{(DateTime.UtcNow - _start).TotalSeconds,7:0.000}s [t{Environment.CurrentManagedThreadId,2}] {message}");
        lock (_gate)
        {
            Console.WriteLine(line);
            if (path is not null) File.AppendAllText(path, line + Environment.NewLine);
        }
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Write($"[{logLevel}] {formatter(state, exception)}{(exception is null ? "" : " " + exception)}");
}
