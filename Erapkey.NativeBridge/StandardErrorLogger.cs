using Microsoft.Extensions.Logging;

namespace Erapkey.NativeBridge;

/// <summary>
/// Writes log lines to standard error. In the simulator `simctl launch --stderr` collects them, so a failing CI run
/// shows what Core logged; on a device they go to the system log of the app process. Messages never carry secrets.
/// </summary>
internal sealed class StandardErrorLoggerProvider : ILoggerProvider
{
    private static readonly object Gate = new();

    public ILogger CreateLogger(string categoryName) => new Logger(ShortName(categoryName));

    public void Dispose() { }

    private static string ShortName(string category) =>
        category.LastIndexOf('.') is var dot and >= 0 ? category[(dot + 1)..] : category;

    private sealed class Logger(string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;

            var line = $"[Erapkey {logLevel} {category}] {formatter(state, exception)}";
            if (exception is not null)
                line += $" | {exception.GetType().Name}: {exception.Message}";
            lock (Gate)
                Console.Error.WriteLine(line);
        }
    }
}
