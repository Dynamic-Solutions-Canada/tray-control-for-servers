namespace TrayControlForServers.Tests;

/// <summary>Runs named scenarios in order on one thread, as the app's UI thread would, and stops at the first failure.</summary>
public static class Harness
{
    public static int Run(params (string Name, Func<Task> Body)[] scenarios)
    {
        foreach (var (name, body) in scenarios)
        {
            try
            {
                SingleThreadContext.Run(body, TimeSpan.FromSeconds(15));
                Console.WriteLine("PASS: " + name);
            }
            catch (Exception e)
            {
                Console.WriteLine($"FAIL: {name}\n{e}");
                return 1;
            }
        }

        Console.WriteLine($"All {scenarios.Length} scenarios passed.");
        return 0;
    }

    /// <summary>A scenario with nothing to await.</summary>
    public static Func<Task> Sync(Action body) => () =>
    {
        body();
        return Task.CompletedTask;
    };

    public static void Check(bool condition, string what)
    {
        if (!condition)
        {
            throw new Exception("Expected: " + what);
        }
    }

    public static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new Exception($"{what}: expected\n{expected}\nbut got\n{actual}");
        }
    }

    public static void Near(double expected, double actual, string what)
    {
        if (Math.Abs(expected - actual) > 0.01)
        {
            throw new Exception($"{what}: expected {expected}, got {actual}");
        }
    }
}
