using System.IO;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// Owner 2026-11-11: the address ENTER REALM connects to. It used to be 127.0.0.1 for everybody; with the server on another
/// computer of the network it is that computer's address. It is kept in <c>runtime\server-address.txt</c> (one line); a missing,
/// empty or invalid file means this computer, so an installation that never set it behaves exactly as before.
/// </summary>
internal static class ServerAddress
{
    public const string Local = "127.0.0.1";
    public const string FileName = "server-address.txt";

    public static string Read(string runtime)
    {
        try
        {
            string path = Path.Combine(runtime, FileName);
            if (!File.Exists(path)) return Local;
            string value = File.ReadLines(path).FirstOrDefault()?.Trim() ?? string.Empty;
            return IsValid(value) ? value : Local;
        }
        catch (IOException) { return Local; }
        catch (UnauthorizedAccessException) { return Local; }
    }

    public static void Write(string runtime, string address)
    {
        if (!IsValid(address)) throw new ArgumentException("The server address is not a host name or an IP address.", nameof(address));
        File.WriteAllText(Path.Combine(runtime, FileName), address.Trim() + Environment.NewLine);
    }

    /// <summary>A host name or an IPv4 address: letters, digits, dots and hyphens only, up to 253 characters.</summary>
    public static bool IsValid(string? value)
    {
        value = value?.Trim();
        if (string.IsNullOrEmpty(value) || value.Length > 253) return false;
        return value.All(c => char.IsAsciiLetterOrDigit(c) || c == '.' || c == '-') && !value.StartsWith('.') && !value.StartsWith('-');
    }
}
