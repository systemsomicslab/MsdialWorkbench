using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Service;
using CompMs.App.Msdial.Model.Setting;
using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Database;
using CompMs.Common.Enum;
using CompMs.Common.Interfaces;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.Algorithm.Alignment;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialDimsCore.Parameter;
using CompMs.MsdialGcMsApi.DataObj;
using CompMs.MsdialGcMsApi.Parameter;
using CompMs.MsdialImmsCore.Parameter;
using CompMs.MsdialLcImMsApi.Parameter;
using CompMs.MsdialLcMsApi.DataObj;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Reactive.Bindings;
using Reactive.Bindings.Notifiers;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.App.Msdial.ViewModel.Setting.Tests;

/// <summary>
/// "Peak count filter" and "N% detected in at least one group" are percentages from 0 to 100 in the boxes of the alignment
/// page, in the parameter, in the method file and in <see cref="PeakAligner"/>.
/// </summary>
[TestClass]
public class AlignmentPercentFilterTests
{
    // Files 0 to 3 are class A, files 4 to 7 are class B.
    private static readonly int[][] DetectedIn = { new[] { 0, }, new[] { 0, 1, 2, }, new[] { 0, 1, 4, 5, }, new[] { 0, 1, 2, 3, 4, 5, 6, 7, }, };

    [TestMethod]
    [DataRow(typeof(MsdialLcmsParameter))]
    [DataRow(typeof(MsdialGcmsParameter))]
    [DataRow(typeof(MsdialDimsParameter))]
    [DataRow(typeof(MsdialImmsParameter))]
    [DataRow(typeof(MsdialLcImMsParameter))]
    public void TheTypedPeakCountFilterRemovesTheRowsDetectedInFewerFiles(Type type) {
        var parameter = CreateParameter(type);
        using var page = CreatePage(parameter);

        page.PeakCountFilter.Value = "50";
        Assert.IsTrue(page.Model.TryCommit());

        Assert.AreEqual("4 files, 8 files", RowsAfterAlignment(parameter));
        Assert.AreEqual("50", page.PeakCountFilter.Value);
        CollectionAssert.Contains(parameter.ParametersAsText(), "Peak count filter: 50");
    }

    [TestMethod]
    [DataRow(typeof(MsdialLcmsParameter))]
    [DataRow(typeof(MsdialGcmsParameter))]
    [DataRow(typeof(MsdialDimsParameter))]
    [DataRow(typeof(MsdialImmsParameter))]
    [DataRow(typeof(MsdialLcImMsParameter))]
    public void TheTypedNPercentRemovesTheRowsDetectedInFewerFilesOfEveryGroup(Type type) {
        var parameter = CreateParameter(type);
        using var page = CreatePage(parameter);

        page.NPercentDetectedInOneGroup.Value = "75";
        Assert.IsTrue(page.Model.TryCommit());

        // "4 files" is found in 2 of the 4 files of either class.
        Assert.AreEqual("3 files, 8 files", RowsAfterAlignment(parameter));
        Assert.AreEqual("75", page.NPercentDetectedInOneGroup.Value);
        CollectionAssert.Contains(parameter.ParametersAsText(), "N percent detected in one group: 75");
    }

    /// <summary>The page used to store 0.5 for a typed 50, and the alignment read it as 0.5 %: a rerun gives the same rows.</summary>
    [TestMethod]
    [DataRow(typeof(MsdialLcmsParameter))]
    [DataRow(typeof(MsdialGcmsParameter))]
    public void AValueSavedByAnOlderVersionIsShownAsItWasApplied(Type type) {
        var parameter = CreateParameter(type);
        parameter.PeakCountFilter = 0.5f;
        parameter.NPercentDetectedInOneGroup = 0.75f;
        using var page = CreatePage(parameter);

        Assert.AreEqual("0.5", page.PeakCountFilter.Value);
        Assert.AreEqual("0.75", page.NPercentDetectedInOneGroup.Value);
        Assert.IsFalse(page.PeakCountFilter.HasErrors);
        Assert.IsFalse(page.NPercentDetectedInOneGroup.HasErrors);
        Assert.IsTrue(page.Model.TryCommit());

        Assert.AreEqual(0.5f, parameter.PeakCountFilter);
        Assert.AreEqual(0.75f, parameter.NPercentDetectedInOneGroup);
        Assert.AreEqual("1 file, 3 files, 4 files, 8 files", RowsAfterAlignment(parameter));
    }

    /// <summary>"Run" of a GC-MS project waits until no box of any page has an error.</summary>
    [TestMethod]
    public void AValueSavedByAnOlderVersionDoesNotStopTheRunOfGcms() {
        var parameter = CreateParameter(typeof(MsdialGcmsParameter));
        parameter.PeakCountFilter = 0.5f;
        parameter.NPercentDetectedInOneGroup = 0.75f;
        using var method = new MethodSettingViewModel(CreateMethodModel(parameter), Observable.Return(true));

        Assert.IsFalse(method.ObserveHasErrors.Value);

        method.SettingViewModels.OfType<GcmsAlignmentParameterSettingViewModel>().Single().PeakCountFilter.Value = "150";
        Assert.IsTrue(method.ObserveHasErrors.Value);
    }

    [TestMethod]
    [DataRow(typeof(MsdialLcmsParameter))]
    [DataRow(typeof(MsdialGcmsParameter))]
    public void TheBoxesTakeEveryPercentageFrom0To100(Type type) {
        var parameter = CreateParameter(type);
        using var page = CreatePage(parameter);

        foreach (var box in new[] { page.PeakCountFilter, page.NPercentDetectedInOneGroup, }) {
            foreach (var wrong in new[] { "100.1", "150", "-1", "half", "", }) {
                box.Value = wrong;
                Assert.IsTrue(box.HasErrors, wrong);
            }
            foreach (var right in new[] { "0", "100", "33.3", }) {
                box.Value = right;
                Assert.IsFalse(box.HasErrors, right);
            }
        }
        Assert.IsTrue(page.Model.TryCommit());

        Assert.AreEqual(33.3f, parameter.PeakCountFilter);
        Assert.AreEqual(33.3f, parameter.NPercentDetectedInOneGroup);
    }

    [TestMethod]
    [DataRow(typeof(MsdialLcmsParameter))]
    [DataRow(typeof(MsdialGcmsParameter))]
    public void AMethodFileShowsItsOwnNumbers(Type type) {
        var parameter = CreateParameter(type);
        var model = CreateMethodModel(parameter);
        using var page = new Page(model.AlignmentParameterSettingModel!);
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".txt");
        try {
            File.WriteAllLines(path, new[] { "Peak count filter: 50", "N percent detected in one group: 75", });
            model.LoadParameterFile(path);
        }
        finally {
            File.Delete(path);
        }

        Assert.AreEqual("50", page.PeakCountFilter.Value);
        Assert.AreEqual("75", page.NPercentDetectedInOneGroup.Value);
        Assert.IsFalse(page.PeakCountFilter.HasErrors);
        Assert.IsFalse(page.NPercentDetectedInOneGroup.HasErrors);
    }

    private static ParameterBase CreateParameter(Type type) {
        var parameter = (ParameterBase)Activator.CreateInstance(type)!;
        parameter.ProjectParam.ProjectFolderPath = Path.GetTempPath();
        parameter.FileID_ClassName = Enumerable.Range(0, 8).ToDictionary(id => id, id => id < 4 ? "A" : "B");
        parameter.FileID_AnalysisFileType = Enumerable.Range(0, 8).ToDictionary(id => id, _ => AnalysisFileType.Sample);
        return parameter;
    }

    private static List<AnalysisFileBean> CreateFiles() {
        return Enumerable.Range(0, 8)
            .Select(id => new AnalysisFileBean { AnalysisFileId = id, AnalysisFileName = $"file{id}", AnalysisFileClass = id < 4 ? "A" : "B", AnalysisFileType = AnalysisFileType.Sample, })
            .ToList();
    }

    private static Page CreatePage(ParameterBase parameter) {
        var files = CreateFiles();
        var alignments = new AlignmentFileBeanModelCollection(new List<AlignmentFileBean>(), files);
        return new Page(parameter is MsdialGcmsParameter gcms
            ? new GcmsAlignmentParameterSettingModel(gcms, DateTime.Now, new AnalysisFileBeanModelCollection(files), alignments, ProcessOption.All, new MessageBroker())
            : new AlignmentParameterSettingModel(parameter, DateTime.Now, files, alignments, ProcessOption.All));
    }

    private static MethodSettingModel CreateMethodModel(ParameterBase parameter) {
        var files = CreateFiles();
        IMsdialDataStorage<ParameterBase> storage = parameter is MsdialGcmsParameter gcms
            ? new MsdialGcmsDataStorage { AnalysisFiles = files, MsdialGcmsParameter = gcms, }
            : new MsdialLcmsDataStorage { AnalysisFiles = files, MsdialLcmsParameter = (MsdialLcmsParameter)parameter, };
        return new MethodSettingModel(ProcessOption.All,
            new AnalysisFileBeanModelCollection(files),
            new AlignmentFileBeanModelCollection(new List<AlignmentFileBean>(), files),
            storage, (_, _, _) => Task.CompletedTask,
            new FilePropertiesModel(parameter.ProjectParam), new StudyContextModel(parameter.ProjectParam), new MessageBroker());
    }

    private static string RowsAfterAlignment(ParameterBase parameter) {
        var aligner = new RowsFactory(parameter).CreatePeakAligner();
        aligner.ProviderFactory = new EmptyDataProviderFactory();
        var container = aligner.Alignment(CreateFiles(), new AlignmentFileBean { FileID = 0, }, null);
        return string.Join(", ", container.AlignmentSpotProperties.Select(spot => spot.Name));
    }

    /// <summary>The two boxes of the page, which has one view model for GC-MS and one for the other modes.</summary>
    private sealed class Page : IDisposable
    {
        private readonly IDisposable _viewModel;

        public Page(IAlignmentParameterSettingModel model) {
            Model = model;
            switch (model) {
                case GcmsAlignmentParameterSettingModel gcms:
                    var gcmsPage = new GcmsAlignmentParameterSettingViewModel(gcms, Observable.Return(true));
                    (PeakCountFilter, NPercentDetectedInOneGroup, _viewModel) = (gcmsPage.PeakCountFilter, gcmsPage.NPercentDetectedInOneGroup, gcmsPage);
                    break;
                default:
                    var page = new AlignmentParameterSettingViewModel((AlignmentParameterSettingModel)model, Observable.Return(true));
                    (PeakCountFilter, NPercentDetectedInOneGroup, _viewModel) = (page.PeakCountFilter, page.NPercentDetectedInOneGroup, page);
                    break;
            }
        }

        public IAlignmentParameterSettingModel Model { get; }
        public ReactiveProperty<string> PeakCountFilter { get; }
        public ReactiveProperty<string> NPercentDetectedInOneGroup { get; }

        public void Dispose() => _viewModel.Dispose();
    }

    /// <summary>Joins one row per entry of <see cref="DetectedIn"/>; the other steps change nothing, so only the filters of <see cref="PeakAligner"/> remove rows.</summary>
    private sealed class RowsFactory : AlignmentProcessFactory, IPeakJoiner, IGapFiller, IAlignmentRefiner
    {
        public RowsFactory(ParameterBase parameter) : base(parameter, new IupacDatabase()) { }

        public override PeakAligner CreatePeakAligner() => new PeakAligner(this, null);
        public override DataAccessor CreateDataAccessor() => new EmptyDataAccessor();
        public override IPeakJoiner CreatePeakJoiner() => this;
        public override IGapFiller CreateGapFiller() => this;
        public override IAlignmentRefiner CreateAlignmentRefiner() => this;

        public List<AlignmentSpotProperty> Join(IReadOnlyList<AnalysisFileBean> analysisFiles, int referenceId, DataAccessor accessor) {
            return DetectedIn.Select((detected, id) => new AlignmentSpotProperty
            {
                MasterAlignmentID = id,
                AlignmentID = id,
                AlignedPeakProperties = analysisFiles.Select(file => new AlignmentChromPeakFeature
                {
                    FileID = file.AnalysisFileId,
                    FileName = file.AnalysisFileName,
                    MasterPeakID = detected.Contains(file.AnalysisFileId) ? id : -1,
                    PeakID = detected.Contains(file.AnalysisFileId) ? id : -1,
                    Name = detected.Length == 1 ? "1 file" : $"{detected.Length} files",
                    PeakHeightTop = detected.Contains(file.AnalysisFileId) ? 1000d : 0d,
                    ChromXsLeft = new ChromXs(id + .9d),
                    ChromXsTop = new ChromXs(id + 1d),
                    ChromXsRight = new ChromXs(id + 1.1d),
                }).ToList(),
                AlignmentDriftSpotFeatures = new List<AlignmentSpotProperty>(),
            }).ToList();
        }

        public bool NeedsGapFill(AlignmentSpotProperty spot, AnalysisFileBean analysisFile) => false;
        public void GapFill(Ms1Spectra ms1Spectra, RawSpectra rawSpectra, IReadOnlyList<RawSpectrum> spectra, AlignmentSpotProperty spot, int fileID) { }

        public (List<AlignmentSpotProperty>, List<int>) Refine(IList<AlignmentSpotProperty> alignments) {
            return (alignments.ToList(), alignments.Select(spot => spot.MasterAlignmentID).ToList());
        }
    }

    private sealed class EmptyDataAccessor : DataAccessor
    {
        public override ChromatogramPeakInfo AccumulateChromatogram(AlignmentChromPeakFeature peak, AlignmentSpotProperty spot, Ms1Spectra ms1Spectra, float ms1MassTolerance) => null!;
        public override List<IMSScanProperty> GetMSScanProperties(AnalysisFileBean analysisFile) => throw new NotSupportedException();
    }

    private sealed class EmptyDataProviderFactory : IDataProviderFactory<AnalysisFileBean>, IDataProvider
    {
        private static readonly ReadOnlyCollection<RawSpectrum> Empty = new List<RawSpectrum>().AsReadOnly();

        public IDataProvider Create(AnalysisFileBean source) => this;
        public ReadOnlyCollection<RawSpectrum> LoadMsSpectrums() => Empty;
        public ReadOnlyCollection<RawSpectrum> LoadMs1Spectrums() => Empty;
        public ReadOnlyCollection<RawSpectrum> LoadMsNSpectrums(int level) => Empty;
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsSpectrumsAsync(CancellationToken token) => Task.FromResult(Empty);
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMs1SpectrumsAsync(CancellationToken token) => Task.FromResult(Empty);
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsNSpectrumsAsync(int level, CancellationToken token) => Task.FromResult(Empty);
    }
}
