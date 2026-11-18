using System.IO;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// The game account of a computer that only plays (the client-only program): <c>runtime\account.txt</c>, in the format the server
/// side already uses ("Account: x" and "Password: y"). It is read without creating anything (a random account made here
/// would not exist on the server) and written only when the person changes it.
/// </summary>
internal static class ClientCredentials
{
    /// <summary>The legacy DAoC login packet has a 20-character password field.</summary>
    public const int MaximumPasswordLength = 20;

    public static (string Account, string Password) Read(string runtime)
    {
        string path = Path.Combine(runtime, "account.txt");
        if (!File.Exists(path)) return (string.Empty, string.Empty);
        try
        {
            var values = File.ReadLines(path).Select(line => line.Split(':', 2)).Where(parts => parts.Length == 2)
                .GroupBy(parts => parts[0].Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First()[1].Trim(), StringComparer.OrdinalIgnoreCase);
            return (values.GetValueOrDefault("Account", string.Empty), values.GetValueOrDefault("Password", string.Empty));
        }
        catch (IOException) { return (string.Empty, string.Empty); }
    }

    public static bool IsValid(string account, string password) =>
        !string.IsNullOrWhiteSpace(account) && account.Trim().Length <= 20 &&
        !string.IsNullOrEmpty(password) && password.Length <= MaximumPasswordLength &&
        !account.Contains('\n') && !password.Contains('\n') && !account.Contains('\r') && !password.Contains('\r');

    /// <summary>Writes account.txt when the values differ from what it holds; returns true when it was written.</summary>
    public static bool WriteIfChanged(string runtime, string account, string password)
    {
        account = account.Trim();
        if (Read(runtime) == (account, password)) return false;
        File.WriteAllText(Path.Combine(runtime, "account.txt"), $"Account: {account}\r\nPassword: {password}\r\n");
        return true;
    }
}
