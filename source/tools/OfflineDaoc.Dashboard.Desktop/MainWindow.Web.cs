using OfflineDaoc.Dashboard.Desktop.Web;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// The web service switch of the OPTIONS tab (owner 2026-11-18). This window is never the <c>--client</c> one (that has its own
/// window and does not come here), and the service stays off until the owner turns it on.
/// </summary>
public partial class MainWindow
{
    private WebService? _web;
    private WebSettings _webSettings = new();

    private void SetUpWeb()
    {
        _webSettings = WebSettings.Load(_install.Runtime);
        WebServiceEnabled.IsChecked = _webSettings.ServiceEnabled;
        WebServiceEnabled.Click += async (_, _) => await ApplyWebSettingAsync();
        Closed += (_, _) => _web?.StopAsync().GetAwaiter().GetResult();
        _ = StartWebIfEnabledAsync();
    }

    private async Task StartWebIfEnabledAsync()
    {
        if (!WebPolicy.ShouldStart(clientMode: false, _webSettings.ServiceEnabled))
            return;
        await StartWebAsync();
    }

    private async Task StartWebAsync()
    {
        _web ??= new WebService(_install, _server);
        (bool started, string message) = await _web.StartAsync();
        WebStatus.Text = started
            ? $"On: open {message} in a browser on the local network (read only; REFRESH is a button of the page)."
            : message;
        if (!started)
        {
            await _web.StopAsync();
            _web = null;
        }
    }

    private async Task ApplyWebSettingAsync()
    {
        bool wanted = WebServiceEnabled.IsChecked == true;
        WebServiceEnabled.IsEnabled = false;
        try
        {
            if (wanted)
            {
                await StartWebAsync();
                wanted = _web != null;
            }
            else if (_web != null)
            {
                await _web.StopAsync();
                _web = null;
                WebStatus.Text = "Off. Turn it on to open the dashboard in a browser on the local network (read only).";
            }

            WebServiceEnabled.IsChecked = wanted;
            _webSettings.ServiceEnabled = wanted;
            _webSettings.Save(_install.Runtime);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            WebStatus.Text = "The setting could not be saved: " + ex.Message;
        }
        finally
        {
            WebServiceEnabled.IsEnabled = true;
        }
    }
}
