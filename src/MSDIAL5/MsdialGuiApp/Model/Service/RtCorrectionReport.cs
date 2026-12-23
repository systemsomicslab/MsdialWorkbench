using CompMs.MsdialCore.DataObj;
using CompMs.MsdialLcMsApi.Algorithm.Alignment;
using Reactive.Bindings.Notifiers;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace CompMs.App.Msdial.Model.Service;

/// <summary>
/// The page the automatic alignment RT correction of an alignment result is written as
/// (<see cref="AutomaticRtCorrectionHtmlReport"/>), and how a person gets to it: offered when the
/// alignment ends, and from the alignment navigator afterwards.
/// </summary>
internal static class RtCorrectionReport
{
    private const string Caption = "Automatic alignment RT correction";

    /// <summary>The page's path, or null when the result has none.</summary>
    public static string? PathOf(AlignmentFileBean alignmentFile) {
        if (string.IsNullOrEmpty(alignmentFile.FilePath)) {
            return null;
        }
        var path = AutomaticAlignmentRtCorrectionWorkflow.ReportPathFor(alignmentFile);
        return File.Exists(path) ? path : null;
    }

    /// <summary>
    /// Says what the correction did and, when it left a page, asks whether to open it.
    /// </summary>
    public static void Announce(IMessageBroker broker, AlignmentFileBean alignmentFile, string content, MessageSeverity severity, Action<string>? open = null) {
        var path = PathOf(alignmentFile);
        var request = new MessageRequest
        {
            Caption = Caption,
            Content = path is null ? content : content + Environment.NewLine + Environment.NewLine + "Open the report in your web browser? You can also open it later: right-click the alignment result in the navigator.",
            Severity = severity,
            AsksYesNo = path is not null,
        };
        broker.Publish(request);
        if (path is not null && request.Result == true) {
            Open(broker, path, open);
        }
    }

    public static void Open(IMessageBroker broker, string path, Action<string>? open = null) {
        try {
            (open ?? OpenInBrowser).Invoke(path);
        }
        catch (Exception ex) when (ex is Win32Exception || ex is IOException) {
            broker.Publish(new MessageRequest
            {
                Caption = Caption,
                Content = $"The report could not be opened: {ex.Message}{Environment.NewLine}{Environment.NewLine}It is here:{Environment.NewLine}{path}",
                Severity = MessageSeverity.Error,
            });
        }
    }

    private static void OpenInBrowser(string path) {
        using (Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, })) {
        }
    }
}
