using System.Diagnostics;
using LeakFindr.Core;
using LeakFindr.Core.Providers;

namespace LeakFindr.Platform;

/// <summary>Opens Plaid's page in the default browser, and nothing else.</summary>
public sealed class SystemBrowser : IBrowser
{
    public void Open(Uri page)
    {
        if (!IsPlaid(page))
            throw new LeakFindrException("Plaid gave an unexpected address to open, so it was not opened.");
        Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true })?.Dispose();
    }

    internal static bool IsPlaid(Uri page) =>
        page.IsAbsoluteUri
        && page.Scheme == Uri.UriSchemeHttps
        && page.IsDefaultPort
        && page.UserInfo.Length == 0
        && page.IdnHost.EndsWith(".plaid.com", StringComparison.OrdinalIgnoreCase);
}
