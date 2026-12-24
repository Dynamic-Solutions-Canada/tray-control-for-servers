// Stand-ins for the kit's interface text and NLog, in the real types' namespaces so linked files compile
// unchanged on Linux.
#pragma warning disable IDE0130

namespace WinUIAppKit.Localization
{
    /// <summary>Returns keys instead of text; the harnesses assert on keys, never on wording.</summary>
    public static class UiText
    {
        public static string Format(string key, params (string Name, object? Value)[] values) => key;
    }
}

namespace NLog
{
    /// <summary>Discards log lines, except unexpected errors, which no scenario should cause.</summary>
    public sealed class Logger
    {
        public void Info(string message, params object?[] args) { }

        public void Warn(Exception ex, string message, params object?[] args) { }

        public void Error(Exception ex, string message, params object?[] args) => Console.WriteLine("LOGGED ERROR: " + ex);
    }

    public static class LogManager
    {
        public static Logger GetCurrentClassLogger() => new();
    }
}

#pragma warning restore IDE0130
