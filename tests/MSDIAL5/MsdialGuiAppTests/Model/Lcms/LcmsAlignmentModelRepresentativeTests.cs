using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Service;
using CompMs.App.Msdial.Utility.Tests;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialLcmsApi.Parameter;
using CompMs.MsdialLcMsApi.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings.Notifiers;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace CompMs.App.Msdial.Model.Lcms.Tests;

/// <summary>
/// "Set as representative sample" on a loaded LC-MS alignment result: the sample's deconvoluted MS2 becomes the spot's in
/// the alignment result's spectra file, which the spot's views, MS/MS search and exports read, and it can be undone.
/// </summary>
[TestClass]
public class LcmsAlignmentModelRepresentativeTests
{
    private string _folder = string.Empty;

    [TestInitialize]
    public void Setup() {
        _folder = Path.Combine(Path.GetTempPath(), $"msdial-lcms-rep-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_folder);
        TestApplication.Ensure();
    }

    [TestCleanup]
    public void Cleanup() {
        TestApplication.WaitForBackgroundWork();
        Directory.Delete(_folder, recursive: true);
    }

    [TestMethod]
    public async Task TheNewRepresentativesMs2BecomesTheSpotsSpectrumAndUndoPutsTheOldOneBack() {
        var files = new List<AnalysisFileBean>
        {
            SampleWithMs2(0, "A", fragmentMz: 100d),
            SampleWithMs2(1, "B", fragmentMz: 200d),
        };
        var alignmentFile = new AlignmentFileBean
        {
            FileID = 0,
            FileName = "alignment",
            FilePath = Path.Combine(_folder, "alignment.arf2"),
            EicFilePath = Path.Combine(_folder, "alignment.EIC.aef"),
            SpectraFilePath = Path.Combine(_folder, "alignment.dcl"),
        };
        var spot = new AlignmentSpotProperty
        {
            MasterAlignmentID = 0,
            AlignmentID = 0,
            RepresentativeFileID = 0,
            TimesCenter = new ChromXs(5d),
            MassCenter = 300d,
            AlignedPeakProperties = files.Select(file => new AlignmentChromPeakFeature
            {
                FileID = file.AnalysisFileId,
                FileName = file.AnalysisFileName,
                MasterPeakID = 0,
                PeakID = 0,
                Mass = 300d,
                ChromXsTop = new ChromXs(5d),
                ChromXsLeft = new ChromXs(4.9d),
                ChromXsRight = new ChromXs(5.1d),
                MS2RawSpectrumID = 1,
                MS2RawSpectrumID2CE = new Dictionary<int, double> { [1] = 30d },
            }).ToList(),
            AlignmentDriftSpotFeatures = new List<AlignmentSpotProperty>(),
        };
        spot.SetAdductType(AdductIon.GetAdductIon("[M+H]+"));
        new AlignmentResultContainer { AlignmentSpotProperties = new ObservableCollection<AlignmentSpotProperty> { spot }, }.Save(alignmentFile);
        // As the alignment wrote it: the spot's spectrum is its representative's.
        MsdecResultsWriter.Write(alignmentFile.SpectraFilePath, new List<MSDecResult> { Ms2(100d) });

        var broker = new MessageBroker();
        var messages = new List<string>();
        broker.Subscribe<ShortMessageRequest>(request => messages.Add(request.Content));
        LcmsMethodModel? method = null;
        try {
            var dispatcher = Application.Current.Dispatcher;
            var alignment = dispatcher.Invoke(() => {
                method = CreateMethod(files, _folder, broker);
                method.LoadAlignmentFileAsync(new AlignmentFileBeanModel(alignmentFile, files), CancellationToken.None).Wait();
                return method.AlignmentModel!;
            });
            var loaded = alignment.Ms1Spots.Single();
            Assert.IsTrue(SpinWait.SpinUntil(() => loaded.AlignedPeakPropertiesModelProperty.Value is not null, TimeSpan.FromSeconds(10)), "the aligned peaks load");
            var b = dispatcher.Invoke(() => method!.AnalysisFileModelCollection.AnalysisFiles.Single(file => file.AnalysisFileId == 1));

            await dispatcher.InvokeAsync(() => alignment.SetRepresentativeFileAsync(loaded, b)).Task.Unwrap();

            Assert.AreEqual(0, messages.Count, string.Join("; ", messages));
            Assert.AreEqual(1, loaded.RepresentativeFileID);
            Assert.AreEqual(200d, FragmentOfSpot(alignmentFile), "the spot's spectrum is B's");
            Assert.AreEqual(1, AlignmentResultContainer.Load(alignmentFile).AlignmentSpotProperties.Single().RepresentativeFileID, "the result is saved");

            dispatcher.Invoke(() => alignment.UndoManager.Undo());
            Assert.IsTrue(SpinWait.SpinUntil(() => dispatcher.Invoke(() => loaded.RepresentativeFileID) == 0, TimeSpan.FromSeconds(10)), "undo puts A back");
            TestApplication.WaitForBackgroundWork();
            Assert.AreEqual(100d, FragmentOfSpot(alignmentFile), "and its spectrum");
        }
        finally {
            Application.Current.Dispatcher.Invoke(() => {
                // The samples keep their deconvolution files open for the spectra they were asked for.
                foreach (var file in method?.AnalysisFileModelCollection.AnalysisFiles ?? Enumerable.Empty<AnalysisFileBeanModel>()) {
                    (file as IDisposable)?.Dispose();
                }
                method?.Dispose();
            });
        }
    }

    private AnalysisFileBean SampleWithMs2(int id, string name, double fragmentMz) {
        var file = new AnalysisFileBean
        {
            AnalysisFileId = id,
            AnalysisFileName = name,
            AnalysisFilePath = Path.Combine(_folder, name + ".mzML"),
            DeconvolutionFilePath = Path.Combine(_folder, name + ".dcl"),
            PeakAreaBeanInformationFilePath = Path.Combine(_folder, name + ".mddata"),
            AnalysisFileType = AnalysisFileType.Sample,
            AnalysisFileClass = "QC",
        };
        MsdecResultsWriter.Write(file.DeconvolutionFilePath, new List<MSDecResult> { Ms2(fragmentMz) });
        return file;
    }

    private static MSDecResult Ms2(double fragmentMz) {
        return new MSDecResult { ScanID = 0, PrecursorMz = 300d, Spectrum = new List<SpectrumPeak> { new SpectrumPeak(fragmentMz, 1000d) }, };
    }

    private static double FragmentOfSpot(AlignmentFileBean alignmentFile) {
        return MsdecResultsReader.ReadMSDecResults(alignmentFile.SpectraFilePath, out _, out _).Single().Spectrum.Single().Mass;
    }

    private static LcmsMethodModel CreateMethod(List<AnalysisFileBean> files, string folder, IMessageBroker broker) {
        var parameter = new MsdialLcmsParameter { TargetOmics = TargetOmics.Metabolomics, IonMode = IonMode.Positive, MachineCategory = MachineCategory.LCMS, };
        parameter.ProjectParam.ProjectFolderPath = folder;
        var storage = new MsdialLcmsDataStorage
        {
            MsdialLcmsParameter = parameter,
            AnalysisFiles = files,
            DataBases = DataBaseStorage.CreateEmpty(),
            DataBaseMapper = new DataBaseMapper(),
        };
        var analysisFiles = new AnalysisFileBeanModelCollection(files);
        var alignmentFiles = new AlignmentFileBeanModelCollection(new List<AlignmentFileBean>(), files);
        return new LcmsMethodModel(analysisFiles, alignmentFiles, storage, new NoRawData(), new FilePropertiesModel(parameter.ProjectParam), new StudyContextModel(parameter.ProjectParam), broker);
    }

    private sealed class NoRawData : IDataProviderFactory<AnalysisFileBean>
    {
        public IDataProvider Create(AnalysisFileBean source) => throw new AssertFailedException("The raw data were asked for.");
    }
}
