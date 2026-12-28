using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using OctoPreview.Diagnostics;
using OctoPreview.Localization;
using OctoPreview.Logs;
using OctoPreview.Logs.Report;

namespace OctoPreview.Controls;

/// <summary>
/// "Save logs…": the game's logs of the period, for the chosen pilots, into
/// one zip (owner 29.11). Takes the same pilots and period as the report, so
/// what is picked above is what is saved; the kinds do not narrow it - these
/// are the files as the game wrote them - but "chat" decides whether the chat
/// logs go too. The work is <see cref="LogExport"/>, on a thread of its own.
/// </summary>
public sealed partial class LogToolPanel
{
    private readonly Button _export = Ui.Button(L.T("LogExport"));
    private readonly TextBlock _exportSaid = new();
    private bool _exporting;

    /// <summary>
    /// Where the game's logs are. Set by the window; until it is, there is
    /// nothing to save from and the button is not shown.
    /// </summary>
    public LogFolders? ExportFolders
    {
        get => _exportFolders;
        set
        {
            _exportFolders = value;
            _exportRow.Visibility = value is null ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private LogFolders? _exportFolders;
    private readonly WrapPanel _exportRow = new() { VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };

    private UIElement BuildExportRow()
    {
        AutomationProperties.SetAutomationId(_export, "log.export");
        _export.Margin = new Thickness(0, 0, Ui.Gap2, 4);
        _export.VerticalAlignment = VerticalAlignment.Center;
        _export.Click += (_, _) => ExportLogs();
        _exportRow.Children.Add(_export);

        _exportSaid.FontSize = Ui.BodySize;
        _exportSaid.Foreground = Ui.Sub;
        _exportSaid.TextWrapping = TextWrapping.Wrap;
        _exportSaid.VerticalAlignment = VerticalAlignment.Center;
        _exportSaid.Margin = new Thickness(0, 0, 0, 4);
        _exportRow.Children.Add(_exportSaid);
        return _exportRow;
    }

    private void ExportLogs()
    {
        if (_exportFolders is not { } folders || _exporting || !PeriodIsSet()) return;

        var request = Request();
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = LogExport.SuggestedName(request),
            Filter = L.T("LogExportFilter") + " (*.zip)|*.zip",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        };
        if (dialog.ShowDialog() != true) return;

        var path = dialog.FileName;
        var who = request.Pilots is null ? "everyone" : string.Join(", ", request.Pilots);
        DevLog.Note("export", $"saving logs {request.From:yyyy-MM-dd HH:mm} - {request.To:yyyy-MM-dd HH:mm} UTC, {who}, chat {(request.IncludeChat ? "yes" : "no")}, to {path}");

        SetExporting(true);
        Task.Run(() =>
        {
            try
            {
                var result = LogExport.Export(folders, request, path,
                    (done, total) => Dispatcher.BeginInvoke(() => _exportSaid.Text = L.T("ReportProgress", done, total)),
                    CancellationToken.None);
                Dispatcher.BeginInvoke(() => Exported(path, request, result));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Dispatcher.BeginInvoke(() =>
                {
                    SetExporting(false);
                    Say(Problems.LogExport.ReportAndTell(L.T("LogExportFailed", ex.Message), path, ex), bad: true);
                });
            }
        });
    }

    private void Exported(string path, ReportRequest request, LogExport.Result result)
    {
        SetExporting(false);
        DevLog.Note("export", $"saved {result.Files} file(s), {result.Lines} line(s), pilots {string.Join(", ", result.Pilots)}, {SizeOf(path)} bytes");

        if (result.Files == 0)
        {
            // An empty zip is no use to anybody: none was written.
            Say(L.T("LogExportNothing"), bad: true);
            return;
        }

        // The period as the files are stamped: the custom dates are EVE time,
        // and the line says so, so a fight typed in local time is caught here.
        Say(L.T("LogExportDone", result.Files, result.Pilots.Count,
            request.From.ToString("dd.MM HH:mm"), request.To.ToString("dd.MM HH:mm"), Path.GetFileName(path)), bad: false);
    }

    private void SetExporting(bool on)
    {
        _exporting = on;
        _export.Content = L.T(on ? "LogExporting" : "LogExport");
        if (on) Say("", bad: false);
        Validate();
    }

    private void Say(string text, bool bad)
    {
        _exportSaid.Text = text;
        _exportSaid.Foreground = bad ? Ui.Ailing : Ui.Sub;
    }

    private static long SizeOf(string path)
    {
        try { return File.Exists(path) ? new FileInfo(path).Length : 0; }
        catch (IOException caught) { ExceptionWatch.Caught(caught); return 0; }
    }
}
