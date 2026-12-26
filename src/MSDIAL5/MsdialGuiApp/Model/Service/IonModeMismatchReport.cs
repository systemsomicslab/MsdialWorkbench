using CompMs.Graphics.UI.ProgressBar;
using CompMs.MsdialCore.Algorithm;
using System;
using System.Runtime.ExceptionServices;

namespace CompMs.App.Msdial.Model.Service
{
    /// <summary>
    /// Tells the person that the dataset's ion mode does not match the data, which processing finds when it reads the
    /// first file (<see cref="IonModeCheck"/>).
    /// </summary>
    internal static class IonModeMismatchReport
    {
        /// <summary>
        /// Throws the <see cref="IonModeMismatchException"/> that the file processing in <paramref name="request"/> failed
        /// with, so that it reaches the settings dialog that started the run; does nothing otherwise.
        /// </summary>
        public static void ThrowIfFailedBy(ProgressBarMultiContainerRequest request) {
            if (request.Error is IonModeMismatchException mismatch) {
                ExceptionDispatchInfo.Capture(mismatch).Throw();
            }
        }

        /// <param name="canChangeIonMode">
        /// Whether the ion mode can be changed in the settings that open after the message: true for a new dataset; an
        /// existing dataset keeps the ion mode it was made with.
        /// </param>
        public static MessageRequest CreateMessage(IonModeMismatchException mismatch, bool canChangeIonMode) {
            var what = $"The ion mode is set to {mismatch.SelectedIonMode}, but {mismatch.FileName} has only {mismatch.DetectedIonMode} scans. "
                + "The ion mode may be wrong: please check it. Nothing was processed.";
            var next = canChangeIonMode
                ? $"Click OK to go back to the settings, set the ion mode (to {mismatch.DetectedIonMode} if the data is {mismatch.DetectedIonMode}), and run again."
                : "The ion mode of an existing dataset cannot be changed. Make a new dataset with the right ion mode, or check that the right files are in this one.";
            return new MessageRequest
            {
                Caption = "Please check the ion mode",
                Content = what + Environment.NewLine + Environment.NewLine + next,
                Severity = MessageSeverity.Error,
            };
        }
    }
}
