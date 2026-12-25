using System.Globalization;
using NLog;
using NLog.Config;
using NLog.Targets;
using TrayControlForServers.Core.Protocol;

namespace TrayControlForServers.Core.Host;

/// <summary>
/// Starts the core: requests come in as lines on standard input and messages leave as lines on standard output. It ends
/// when its input does, so it never outlives the interface, however that ended.
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        CoreOptions options;
        try
        {
            options = CoreOptions.Parse(args);
        }
        catch (ArgumentException e)
        {
            Console.Error.WriteLine(e.Message);
            return 2;
        }

        StartLogging();
        var logger = LogManager.GetCurrentClassLogger();
        UseDecimalSign(options.DecimalSign);
        try
        {
            var loop = new MainLoop();
            using var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = false, NewLine = "\n" };
            Session? session = null;
            loop.Run(() =>
            {
                session = new Session(options, new MessageWriter(output, loop.End));
                session.Start();
                ReadRequests(loop, session);
            });
            session?.Dispose();
            return 0;
        }
        catch (Exception e)
        {
            logger.Fatal(e, "The core stopped");
            return 1;
        }
        finally
        {
            LogManager.Shutdown();
        }
    }

    /// <summary>Read standard input on its own thread, as reading a console can't be cancelled, and handle each line on the main one.</summary>
    private static void ReadRequests(MainLoop loop, Session session)
    {
        var thread = new Thread(() =>
        {
            using var input = new StreamReader(Console.OpenStandardInput());
            while (input.ReadLine() is { } line)
            {
                loop.Post(_ => session.Handle(line), null);
            }

            loop.End();
        })
        { IsBackground = true, Name = "Requests" };
        thread.Start();
    }

    /// <summary>The log goes to standard error; the interface keeps it in the app's one log file (LOG-5).</summary>
    private static void StartLogging()
    {
        var target = new ConsoleTarget("log")
        {
            StdErr = true,
            Layout = "${level:uppercase=true}|${logger:shortName=true}|${message}${onexception:inner=|${exception:format=ToString}}",
        };
        var configuration = new LoggingConfiguration();
        configuration.AddRule(LogLevel.Info, LogLevel.Fatal, target);
        LogManager.Configuration = configuration;
    }

    /// <summary>Numbers follow the user's region. Only the decimal sign shows in this app: no figure is long enough to group.</summary>
    private static void UseDecimalSign(string sign)
    {
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.NumberFormat.NumberDecimalSeparator = sign;
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = culture;
    }
}
