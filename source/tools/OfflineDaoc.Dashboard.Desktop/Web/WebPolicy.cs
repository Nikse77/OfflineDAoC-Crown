#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Net;
using System.Net.Sockets;

namespace OfflineDaoc.Dashboard.Desktop.Web;

/// <summary>
/// The rules of the web service that need no window or server to be tested (owner 2026-11-18): when it may start, and on which
/// addresses it may listen.
/// </summary>
internal static class WebPolicy
{
    /// <summary>The port of the service and of the web dashboard (the game uses 10300 and 10400).</summary>
    public const int Port = 10350;

    /// <summary>
    /// Only the normal window starts the service, and only when the owner turned it on. The <c>--client</c> window (a computer that only
    /// plays) never does: it does not even read the setting.
    /// </summary>
    public static bool ShouldStart(bool clientMode, bool serviceEnabled) => !clientMode && serviceEnabled;

    /// <summary>
    /// The addresses to listen on: this computer's own (loopback) and its private IPv4 addresses (the local network). Never every
    /// interface, never a public or link-local address, never IPv6.
    /// </summary>
    public static IReadOnlyList<IPAddress> ListenAddresses(IEnumerable<IPAddress> candidates)
    {
        var result = new List<IPAddress> { IPAddress.Loopback };
        foreach (IPAddress address in candidates)
            if (IsPrivateLan(address) && !result.Contains(address))
                result.Add(address);
        return result;
    }

    public static bool IsPrivateLan(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork)
            return false;
        byte[] b = address.GetAddressBytes();
        return b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] is >= 16 and <= 31;
    }

    /// <summary>The address a browser on the local network opens: the first private one, else this computer's own.</summary>
    public static string BrowserAddress(IReadOnlyList<IPAddress> listening) =>
        $"http://{(listening.FirstOrDefault(IsPrivateLan) ?? IPAddress.Loopback)}:{Port}/";
}
