using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace OfflineDaoc.Dashboard.Desktop;

/// <summary>
/// The "Server Log" tab: the tail of the console log the server keeps in <c>runtime\logs\server-console.log</c>
/// (written by whichever program started the server). The launcher has no such view; it is the one tab added here.
/// </summary>
public partial class MainWindow
{
    private const int LogLineLimit = 400;
    private const int LogWindowBytes = 400_000;

    private readonly DispatcherTimer _logTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private List<string> _logLines = [];
    private string _logFilterKind = "all";
    private bool _readingLog;

    private void SetUpLog()
    {
        LogFilter.TextChanged += (_, _) => ApplyLog();
        LogAll.Click += (_, _) => SetLogFilter("all", LogAll);
        LogRvr.Click += (_, _) => SetLogFilter("rvr", LogRvr);
        LogErrors.Click += (_, _) => SetLogFilter("errors", LogErrors);
        _logTimer.Tick += async (_, _) => await RefreshLogAsync();
        SetLogFilter("all", LogAll);
    }

    private void SetLogFilter(string filter, Button source)
    {
        _logFilterKind = filter;
        foreach (Button button in new[] { LogAll, LogRvr, LogErrors })
        {
            bool active = ReferenceEquals(button, source);
            button.Background = active ? Res("Panel2") : Res("Panel");
            button.BorderBrush = active ? Res("Gold") : Res("Line");
        }

        ApplyLog();
    }

    private async Task RefreshLogAsync()
    {
        if (_readingLog || Tabs.SelectedIndex != TabLog && _logLines.Count > 0) return;
        _readingLog = true;
        try
        {
            _logLines = await Task.Run(() => TailLog(_install.ConsoleLog));
            ApplyLog();
        }
        finally
        {
            _readingLog = false;
        }
    }

    private static List<string> TailLog(string path)
    {
        var lines = new List<string>();
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            long start = Math.Max(0, stream.Length - LogWindowBytes);
            stream.Seek(start, SeekOrigin.Begin);
            using var reader = new StreamReader(stream);
            if (start > 0) reader.ReadLine();
            while (reader.ReadLine() is { } line) lines.Add(line);
        }
        catch (Exception)
        {
            return lines;
        }

        return lines.Count > LogLineLimit ? lines.GetRange(lines.Count - LogLineLimit, LogLineLimit) : lines;
    }

    private void ApplyLog()
    {
        if (LogBox == null) return;
        string query = LogFilter.Text.Trim();
        IEnumerable<string> lines = _logLines;
        if (_logFilterKind == "rvr") lines = lines.Where(line => line.Contains("RVR_") || line.Contains("RvR") || line.Contains("AUTONOMOUS_"));
        if (_logFilterKind == "errors") lines = lines.Where(line => line.Contains("| ERR") || line.Contains("| FTL") || line.Contains("Exception"));
        if (query.Length > 0) lines = lines.Where(line => line.Contains(query, StringComparison.OrdinalIgnoreCase));

        List<string> shown = lines.ToList();
        LogCount.Text = $"{shown.Count} lines";
        LogBox.Document.Blocks.Clear();
        var paragraph = new Paragraph { Margin = new Thickness(0), LineHeight = 17 };
        foreach (string line in shown)
        {
            Brush brush = line.Contains("| ERR") || line.Contains("| FTL") ? LogBrush("#EF8C80")
                : line.Contains("| WRN") ? LogBrush("#E2B45E")
                : line.Contains("RVR_") || line.Contains("AUTONOMOUS_") ? LogBrush("#8FC7F0")
                : LogBrush("#8A94A4");
            paragraph.Inlines.Add(new Run(line) { Foreground = brush });
            paragraph.Inlines.Add(new LineBreak());
        }

        LogBox.Document.Blocks.Add(paragraph);
        LogBox.ScrollToEnd();
    }

    private static Brush LogBrush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
