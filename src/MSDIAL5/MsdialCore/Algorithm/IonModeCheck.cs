using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using System;
using System.Collections.Generic;

namespace CompMs.MsdialCore.Algorithm
{
    /// <summary>
    /// Thrown when the ion mode chosen for a dataset finds no scan in an analysis file, while the file has scans of the
    /// other polarity: the dataset was set up as Positive for negative data, or the other way round. The processing reads
    /// only the scans of the chosen polarity, so it would go on with nothing and leave no peaks.
    /// </summary>
    public sealed class IonModeMismatchException : Exception
    {
        public IonModeMismatchException(string fileName, IonMode selectedIonMode, IonMode detectedIonMode)
            : base($"The ion mode is set to {selectedIonMode}, but {fileName} has only {detectedIonMode} scans.") {
            FileName = fileName;
            SelectedIonMode = selectedIonMode;
            DetectedIonMode = detectedIonMode;
        }

        /// <summary>The analysis file whose scans are all of the other polarity.</summary>
        public string FileName { get; }

        /// <summary>The ion mode of the dataset.</summary>
        public IonMode SelectedIonMode { get; }

        /// <summary>The polarity the file's scans have.</summary>
        public IonMode DetectedIonMode { get; }
    }

    public static class IonModeCheck
    {
        /// <summary>
        /// The ion mode of the scans when none of them has the polarity of <paramref name="ionMode"/> and some have the
        /// other one; null otherwise, including for <see cref="IonMode.Both"/>, for files without scans and for files
        /// whose scans give no polarity.
        /// </summary>
        public static IonMode? FindMismatch(IEnumerable<RawSpectrum> spectra, IonMode ionMode) {
            if (spectra is null) {
                throw new ArgumentNullException(nameof(spectra));
            }
            ScanPolarity selected, other;
            switch (ionMode) {
                case IonMode.Positive:
                    selected = ScanPolarity.Positive;
                    other = ScanPolarity.Negative;
                    break;
                case IonMode.Negative:
                    selected = ScanPolarity.Negative;
                    other = ScanPolarity.Positive;
                    break;
                default:
                    return null;
            }

            var hasOther = false;
            foreach (var spectrum in spectra) {
                if (spectrum.ScanPolarity == selected) {
                    return null;
                }
                hasOther |= spectrum.ScanPolarity == other;
            }
            if (!hasOther) {
                return null;
            }
            return ionMode == IonMode.Positive ? IonMode.Negative : IonMode.Positive;
        }

        /// <summary>
        /// Throws <see cref="IonModeMismatchException"/> when <see cref="FindMismatch"/> finds that the file's scans are
        /// all of the other polarity than <paramref name="ionMode"/>.
        /// </summary>
        public static void ThrowIfMismatch(string fileName, IEnumerable<RawSpectrum> spectra, IonMode ionMode) {
            if (FindMismatch(spectra, ionMode) is IonMode detected) {
                throw new IonModeMismatchException(fileName, ionMode, detected);
            }
        }
    }
}
