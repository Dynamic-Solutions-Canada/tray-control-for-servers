namespace TrayControlForServers.Services.Storage;

/// <summary>
/// The order people know their disks in: hdd2 before hdd10, whatever the case. Written out because the framework's own
/// number-aware comparison needs language data the Linux version doesn't carry.
/// </summary>
public sealed class PathOrder : IComparer<string>
{
    public static PathOrder Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        string a = x ?? "", b = y ?? "";
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            string left = NextPart(a, ref i), right = NextPart(b, ref j);
            int order = char.IsAsciiDigit(left[0]) && char.IsAsciiDigit(right[0])
                ? CompareNumbers(left, right)
                : string.Compare(left, right, StringComparison.OrdinalIgnoreCase);
            if (order != 0)
            {
                return order;
            }
        }

        int rest = (a.Length - i).CompareTo(b.Length - j);
        return rest != 0 ? rest : string.CompareOrdinal(a, b);
    }

    /// <summary>The run of digits or of other characters that starts at <paramref name="at"/>, which moves past it.</summary>
    private static string NextPart(string text, ref int at)
    {
        int start = at;
        bool isNumber = char.IsAsciiDigit(text[at]);
        while (at < text.Length && char.IsAsciiDigit(text[at]) == isNumber)
        {
            at++;
        }

        return text[start..at];
    }

    /// <summary>Compare runs of digits by value. As text, so none is too long.</summary>
    private static int CompareNumbers(string a, string b)
    {
        string left = a.TrimStart('0'), right = b.TrimStart('0');
        return left.Length != right.Length ? left.Length.CompareTo(right.Length) : string.CompareOrdinal(left, right);
    }
}
