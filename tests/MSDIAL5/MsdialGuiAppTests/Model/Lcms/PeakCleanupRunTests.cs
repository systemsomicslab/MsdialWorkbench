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
    public async Task TheRowsThatTheSecondStepRemovedAreInTheSameMessage() {
        const ProcessOption detect = ProcessOption.PeakSpotting | ProcessOption.Identification;
        var runs = await RunAsync(new Ladder(), files: 4, parameter => {
            parameter.PeakPickBaseParam.RemoveTailingPeakArtifacts = true;
            parameter.AlignmentBaseParam.RemoveLadderNoise = true;
            parameter.AlignmentBaseParam.LadderNoiseMinRows = 3;
            parameter.RetentionTimeAlignmentTolerance = .05f;
        }, detect | ProcessOption.Alignment, ProcessOption.Alignment, detect);
        var messages = runs.Select(run => run.Single(m => m.Caption == "Peak cleanup")).ToArray();
        var rows = File.ReadAllLines(Path.Combine(_folder, "aligned.mdremovedrows.tsv")).Length - 1;
        Assert.IsTrue(rows > 3, $"{rows} rows");
        var expected = $"Alignment rows removed as ladder noise: {rows}. The removed rows are listed in aligned.mdremovedrows.tsv in {_folder}.";

        var lines = messages[0].Content.Split([Environment.NewLine], StringSplitOptions.None);
        Assert.AreEqual(2, lines.Length, messages[0].Content);
        StringAssert.Contains(lines[0], " detected peaks removed");
        Assert.AreEqual(expected, lines[1]);
        Assert.AreEqual(4, messages[0].Details!.Split([Environment.NewLine], StringSplitOptions.None).Length, "One line for each file.");
        Assert.AreEqual(MessageSeverity.Information, messages[0].Severity);

        Assert.AreEqual(expected, messages[1].Content, "The alignment was repeated alone.");
        Assert.IsNull(messages[1].Details);
        Assert.AreEqual(lines[0], messages[2].Content, "There was no alignment.");
    }

    [TestMethod]
    public void ATableThatCouldNotBeWrittenIsAWarning() {
        var message = LcmsMethodModel.CreatePeakCleanupNotice([
            new PeakCleanupSummary("sample01", 5, [], Path.Combine(_folder, "sample01.mdremovedpeaks.tsv"), null),
            new PeakCleanupSummary("sample02", 7, [], Path.Combine(_folder, "sample02.mdremovedpeaks.tsv"), "It is in use."),
        ], removedRows: null)!;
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

    private async Task<List<MessageRequest>> RunAsync(bool cleanup) => (await RunAsync(new SpikeOnTail(), files: 1, parameter => {
        parameter.PeakPickBaseParam.RemoveTailingPeakArtifacts = cleanup;
        parameter.PeakPickBaseParam.TailingPeakCleanupStrength = TailingPeakCleanupStrength.Strong;
    }, ProcessOption.PeakSpotting | ProcessOption.Identification)).Single();

    /// <summary>The messages of each run, one after the other in the same project.</summary>
    private async Task<List<List<MessageRequest>>> RunAsync(IDataProviderFactory<AnalysisFileBean> raw, int files, Action<MsdialLcmsParameter> configure, params ProcessOption[] options) {
        var parameter = new MsdialLcmsParameter
        {
            TargetOmics = TargetOmics.Metabolomics, IonMode = IonMode.Positive, MachineCategory = MachineCategory.LCMS,
            MinimumAmplitude = 1000d, RetentionTimeEnd = 6f,
        };
        configure(parameter);
        parameter.ProjectParam.ProjectFolderPath = _folder;
        parameter.ProjectParam.ProjectFileName = "project.mddata";
        var storage = new MsdialLcmsDataStorage
        {
            MsdialLcmsParameter = parameter,
            AnalysisFiles = Enumerable.Range(0, files).Select(i => AnalysisFile(i, $"sample{i + 1:00}")).ToList(),
            DataBases = DataBaseStorage.CreateEmpty(),
            DataBaseMapper = new DataBaseMapper(),
        };
        parameter.FileID_AnalysisFileType = storage.AnalysisFiles.ToDictionary(file => file.AnalysisFileId, _ => AnalysisFileType.Sample);
        parameter.FileID_ClassName = storage.AnalysisFiles.ToDictionary(file => file.AnalysisFileId, _ => "A");
        var alignment = new AlignmentFileBean
        {
            FileName = "aligned", FilePath = Path.Combine(_folder, "aligned.arf2"),
            EicFilePath = Path.Combine(_folder, "aligned.EIC.aef"), SpectraFilePath = Path.Combine(_folder, "aligned.dcl"),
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
        broker.Subscribe<ProgressBarRequest>(request => {
            using var viewmodel = new ProgressBarVM(request);
            Task.Run(() => request.AsyncAction(viewmodel)).GetAwaiter().GetResult();
            request.Result = true;
        });
        LcmsMethodModel? method = null;
        try {
            Application.Current.Dispatcher.Invoke(() => method = new LcmsMethodModel(new AnalysisFileBeanModelCollection(),
                new AlignmentFileBeanModelCollection([alignment], storage.AnalysisFiles), storage, raw,
                new FilePropertiesModel(parameter.ProjectParam), new StudyContextModel(parameter.ProjectParam), broker));
            var runs = new List<List<MessageRequest>>();
            foreach (var option in options) {
                await method!.RunAsync(option, CancellationToken.None);
                runs.Add([.. messages]);
                messages.Clear();
            }
            return runs;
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
    }

    /// <summary>A persistent ion with shallow bumps, in every file at other times, and a compound that all files have at 3 min.</summary>
    private sealed class Ladder : IDataProviderFactory<AnalysisFileBean>
    {
        public IDataProvider Create(AnalysisFileBean source) => new Provider(Scans(source.AnalysisFileId).ToArray());

        private static IEnumerable<RawSpectrum> Scans(int file) {
            for (int i = 0; i < 600; i++) {
                double Bump(double top) => Math.Exp(-.5d * (i - top) * (i - top) / 16d);
                var ladder = 60000d + 500d * Math.Sin(i) + 20000d * (Bump(60 + 50 * file) + Bump(360 + 50 * file));
                yield return Scan(2 * i, i * .01, 1, [new RawPeakElement { Mz = 200.1, Intensity = ladder }, new RawPeakElement { Mz = 300.2, Intensity = 1d + 200000d * Bump(300) }]);
                yield return Scan(2 * i + 1, i * .01 + .005, 2, []);
            }
        }
    }

    private static RawSpectrum Scan(int index, double time, int level, RawPeakElement[] ions) => new()
    {
        Index = index, ScanStartTime = time, MsLevel = level, ScanPolarity = ScanPolarity.Positive, Spectrum = ions, DefaultArrayLength = ions.Length,
        LowestObservedMz = 200.1, HighestObservedMz = 300.2,
    };

    private sealed class Provider(IReadOnlyList<RawSpectrum> spectra) : BaseDataProvider(spectra) { }
}
