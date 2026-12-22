using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Service;
using CompMs.App.Msdial.Model.Setting;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.Common.Algorithm.PeakPick;
using CompMs.Common.DataObj;
using CompMs.Common.Enum;
using CompMs.Graphics.UI.ProgressBar;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialLcmsApi.Parameter;
using CompMs.MsdialLcMsApi.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings.Notifiers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace CompMs.App.Msdial.Model.Lcms.Tests;

/// <summary>What the person is told of the peak cleanups, which report to the Console otherwise.</summary>
[TestClass]
public sealed class PeakCleanupRunTests
{
    private string _folder = string.Empty;

    [TestInitialize]
    public void Setup() {
        _folder = Path.Combine(Path.GetTempPath(), $"msdial-peak-cleanup-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_folder);
        TestApplication.Ensure();
    }

    [TestCleanup]
    public void Cleanup() {
        TestApplication.WaitForBackgroundWork();
        Directory.Delete(_folder, recursive: true);
    }

    [TestMethod]
    public async Task AFinishedRunSaysWhatWasRemovedAndWhereItIsListed() {
        var message = (await RunAsync(cleanup: true)).Single(m => m.Caption == "Peak cleanup");
        Assert.AreEqual(MessageSeverity.Information, message.Severity);
        StringAssert.StartsWith(message.Content, "1 of 2 detected peaks removed (tail spikes: 1).");
        StringAssert.Contains(message.Content, $"[file].mdremovedpeaks.tsv in {_folder}.");
        Assert.AreEqual("sample01: 1 of 2 detected peaks removed (tail spikes: 1)", message.Details);
        Assert.AreEqual(2, File.ReadAllLines(Path.Combine(_folder, "sample01_202612220000.mdremovedpeaks.tsv")).Length);

        Assert.IsFalse((await RunAsync(cleanup: false)).Any(m => m.Caption == "Peak cleanup"), "Without a cleanup there is nothing to say.");
    }

    [TestMethod]
    public void ATableThatCouldNotBeWrittenIsAWarning() {
        var message = LcmsMethodModel.CreatePeakCleanupNotice([
            new PeakCleanupSummary("sample01", 5, [], Path.Combine(_folder, "sample01.mdremovedpeaks.tsv"), null),
            new PeakCleanupSummary("sample02", 7, [], Path.Combine(_folder, "sample02.mdremovedpeaks.tsv"), "It is in use."),
        ])!;
        Assert.AreEqual(MessageSeverity.Warning, message.Severity);
        StringAssert.StartsWith(message.Content, "0 of 12 detected peaks removed.");
        CollectionAssert.AreEqual(new[] {
            "sample01: 0 of 5 detected peaks removed",
            "sample02: 0 of 7 detected peaks removed; the list could not be written: It is in use.",
        }, message.Details!.Split([Environment.NewLine], StringSplitOptions.None));
    }

    [TestMethod]
    public async Task ATableOpenInAnotherProgramIsSaidBeforeAnythingIsChanged() {
        var files = new List<AnalysisFileBean> { AnalysisFile(0, "sample01"), AnalysisFile(1, "sample02") };
        var parameter = new MsdialLcmsParameter { MinimumAmplitude = 1000d };
        parameter.ProjectParam.ProjectFolderPath = _folder;
        var alignments = new AlignmentFileBeanModelCollection(new List<AlignmentFileBean>(), files);
        var broker = new MessageBroker();
        MessageRequest? message = null;
        broker.Subscribe<MessageRequest>(request => message = request);
        var ran = false;
        var setting = new MethodSettingModel(ProcessOption.All, new AnalysisFileBeanModelCollection(files), alignments,
            new MsdialLcmsDataStorage { AnalysisFiles = files, MsdialLcmsParameter = parameter }, (_, _, _) => { ran = true; return Task.CompletedTask; },
            new FilePropertiesModel(parameter.ProjectParam), new StudyContextModel(parameter.ProjectParam), broker);
        ((PeakDetectionSettingModel)setting.PeakDetectionSettingModel!).PeakPickSettingModel.MinimumAmplitude = 5000;
        var table = Path.Combine(_folder, "sample02_202612220000.mdremovedpeaks.tsv");
        File.WriteAllText(table, "Cleanup");

        using (File.Open(table, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) {
            Assert.IsFalse(await setting.TryRunAsync(CancellationToken.None));
        }

        Assert.IsFalse(ran);
        StringAssert.Contains(message!.Content, table);
        Assert.AreEqual(0, alignments.Files.Count, "No alignment without a result is left in the project.");
        Assert.AreEqual(1000d, parameter.MinimumAmplitude, "The settings are not applied, and stay on the screen.");
        Assert.AreEqual(5000d, ((PeakDetectionSettingModel)setting.PeakDetectionSettingModel!).PeakPickSettingModel.MinimumAmplitude);
    }

    private async Task<List<MessageRequest>> RunAsync(bool cleanup) {
        var parameter = new MsdialLcmsParameter
        {
            TargetOmics = TargetOmics.Metabolomics, IonMode = IonMode.Positive, MachineCategory = MachineCategory.LCMS,
            MinimumAmplitude = 1000d, RetentionTimeEnd = 6f,
        };
        parameter.PeakPickBaseParam.RemoveTailingPeakArtifacts = cleanup;
        parameter.PeakPickBaseParam.TailingPeakCleanupStrength = TailingPeakCleanupStrength.Strong;
        parameter.ProjectParam.ProjectFolderPath = _folder;
        parameter.ProjectParam.ProjectFileName = "project.mddata";
        var storage = new MsdialLcmsDataStorage
        {
            MsdialLcmsParameter = parameter,
            AnalysisFiles = new List<AnalysisFileBean> { AnalysisFile(0, "sample01") },
            DataBases = DataBaseStorage.CreateEmpty(),
            DataBaseMapper = new DataBaseMapper(),
        };
        var broker = new MessageBroker();
        var messages = new List<MessageRequest>();
        broker.Subscribe<MessageRequest>(messages.Add);
        // As the main window runs it, without the window.
        broker.Subscribe<ProgressBarMultiContainerRequest>(request => {
            using var viewmodel = new ProgressBarMultiContainerVM(request);
            Task.Run(viewmodel.RunAsync).GetAwaiter().GetResult();
            request.Result = true;
        });
        LcmsMethodModel? method = null;
        try {
            Application.Current.Dispatcher.Invoke(() => method = new LcmsMethodModel(new AnalysisFileBeanModelCollection(),
                new AlignmentFileBeanModelCollection(new List<AlignmentFileBean>(), new List<AnalysisFileBean>()), storage, new SpikeOnTail(),
                new FilePropertiesModel(parameter.ProjectParam), new StudyContextModel(parameter.ProjectParam), broker));
            await method!.RunAsync(ProcessOption.PeakSpotting | ProcessOption.Identification, CancellationToken.None);
            return messages;
        }
        finally {
            Application.Current.Dispatcher.Invoke(() => method?.Dispose());
        }
    }

    private AnalysisFileBean AnalysisFile(int id, string name) => new()
    {
        AnalysisFileId = id, AnalysisFileName = name, AcquisitionType = AcquisitionType.DDA,
        AnalysisFilePath = Path.Combine(_folder, name + ".mzML"),
        PeakAreaBeanInformationFilePath = Path.Combine(_folder, name + "_202612220000.pai2"),
        DeconvolutionFilePath = Path.Combine(_folder, name + "_202612220000.dcl"),
    };

    /// <summary>A large peak at 1 min with a noisy tail and one small spike on it, at 1.7 min.</summary>
    private sealed class SpikeOnTail : IDataProviderFactory<AnalysisFileBean>
    {
        public IDataProvider Create(AnalysisFileBean source) => new Provider(Scans().ToArray());

        private static IEnumerable<RawSpectrum> Scans() {
            // Four-scan noise cancels under the smoothing but remains in the raw signal support.
            double[] noise = [-.5, 1, .5, -1];
            for (int i = 0; i < 600; i++) {
                double x = i - 100d, g = (i - 169d) / 3d;
                var intensity = 1e9 * Math.Exp(x < 0d ? -.5d * x * x / 64d : -x / 30d) + 1e9 * Math.Exp(-69d / 30d) * .32d * Math.Exp(-.5d * g * g);
                intensity += noise[i % 4] * Math.Min(6e6, .23 * intensity);
                yield return Scan(2 * i, i * .01, 1, [new RawPeakElement { Mz = 200.1, Intensity = intensity }]);
                yield return Scan(2 * i + 1, i * .01 + .005, 2, []);
            }
        }

        private static RawSpectrum Scan(int index, double time, int level, RawPeakElement[] ions) => new()
        {
            Index = index, ScanStartTime = time, MsLevel = level, ScanPolarity = ScanPolarity.Positive, Spectrum = ions, DefaultArrayLength = ions.Length,
            LowestObservedMz = 200.1, HighestObservedMz = 200.1,
        };

        private sealed class Provider(IReadOnlyList<RawSpectrum> spectra) : BaseDataProvider(spectra) { }
    }
}
