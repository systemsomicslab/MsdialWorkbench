using CompMs.App.Msdial.Model.Service;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Export.MbPost;
using CompMs.MsdialCore.Parameter;
using Reactive.Bindings.Notifiers;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace CompMs.App.Msdial.Model.Export
{
    /// <summary>
    /// Writes what an MB-POST submission of the project's raw data needs into a folder of the project, and opens the sheet in the browser.
    /// </summary>
    internal sealed class MbPostSubmissionExportModel
    {
        private readonly IMsdialDataStorage<ParameterBase> _storage;
        private readonly IMessageBroker _broker;

        public MbPostSubmissionExportModel(IMsdialDataStorage<ParameterBase> storage, IMessageBroker broker) {
            _storage = storage ?? throw new ArgumentNullException(nameof(storage));
            _broker = broker ?? throw new ArgumentNullException(nameof(broker));
        }

        public async Task ExportAsync() {
            var now = DateTime.Now;
            var folder = Path.Combine(_storage.Parameter.ProjectFolderPath, "MBPOST_submission_" + now.ToString("yyyyMMddHHmmss"));
            string html;
            try {
                html = await Task.Run(() =>
                {
                    var sheet = MbPostSubmissionSheetBuilder.Build(_storage.Parameter, _storage.AnalysisFiles.ToList(), MbPostSubmissionSheetBuilder.DatabasesOf(_storage.DataBases));
                    return MbPostSubmissionWriter.WriteAll(sheet, folder, now);
                }).ConfigureAwait(false);
            }
            catch (Exception ex) {
                _broker.Publish(new MessageRequest
                {
                    Caption = "MB-POST submission sheet",
                    Content = "The MB-POST submission sheet could not be written.",
                    Details = ex.Message,
                    Severity = MessageSeverity.Error,
                });
                return;
            }

            try {
                using (Process.Start(new ProcessStartInfo(html) { UseShellExecute = true, })) { }
                // A browser that is already running opens the page as a new tab and often stays behind MS-DIAL,
                // so say where the page went; otherwise the button seems to do nothing.
                _broker.Publish(new MessageRequest
                {
                    Caption = "MB-POST",
                    Content = "The page for MB-POST is open in your web browser. If you do not see it, switch to the browser window."
                        + Environment.NewLine + Environment.NewLine + "Saved in:" + Environment.NewLine + folder,
                    Severity = MessageSeverity.Information,
                });
            }
            catch (Exception ex) {
                _broker.Publish(new MessageRequest
                {
                    Caption = "MB-POST submission sheet",
                    Content = $"The sheet was written to {folder}, but it could not be opened.",
                    Details = ex.Message,
                    Severity = MessageSeverity.Warning,
                });
            }
        }
    }
}
