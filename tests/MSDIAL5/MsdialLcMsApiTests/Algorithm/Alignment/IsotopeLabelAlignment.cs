using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Database;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Interfaces;
using CompMs.MsdialCore.Algorithm;
using CompMs.MsdialCore.Algorithm.Alignment;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialLcmsApi.Parameter;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.MsdialLcMsApi.Algorithm.Alignment.Tests;

/// <summary>What a file of a labelling experiment holds.</summary>
internal enum LabelledSample
{
    /// <summary>The compound without label, and its natural isotopes M+1 and M+2.</summary>
    Unlabelled,
    /// <summary>The forms with no, one, two... labels, each lower than the one before.</summary>
    PartlyLabelled,
    /// <summary>The form with every atom labelled, and a tenth of it with one label less.</summary>
    FullyLabelled,
}

/// <summary>A compound of the experiment, named as an annotator names it in a file, or not at all.</summary>
internal sealed record LabelledCompound(string Name, double Mz, double Rt, int Labels, Formula Formula)
{
    public double Spacing { get; init; } = 1.0033548378;
    public string Adduct { get; init; } = "[M+H]+";
    /// <summary>The largest number of labels among the falling forms of a partly labelled file.</summary>
    public int PartlyLabelledForms { get; init; } = 3;
    /// <summary>The height, in the fully labelled files, of an ion one label spacing above the fully labelled form.</summary>
    public double BeyondFullyLabelled { get; init; }
    /// <summary>The files in which a form is annotated, and the score there.</summary>
    public IReadOnlyDictionary<int, float> Annotated { get; init; } = new Dictionary<int, float>();
    /// <summary>The number of labels of the annotated form.</summary>
    public int AnnotatedForm { get; init; }
    /// <summary>False: the annotators only suggest the name (no product-ion spectrum).</summary>
    public bool IsReferenceMatched { get; init; } = true;
    /// <summary>The files that hold a product-ion spectrum of every form that they detect.</summary>
    public IReadOnlyList<int> FilesWithMsms { get; init; } = [];

    public double MzOf(int labels) => Mz + labels * Spacing;
}

/// <summary>
/// Aligns the files of a labelling experiment with <see cref="PeakAligner"/> and the LC-MS refiner. The joined rows are
/// made here, with the isotope numbers that the peak detection of each file gives: a form that is higher than the one
/// before it is no isotope of it, one that is lower is.
/// </summary>
internal sealed class IsotopeLabelAlignment
{
    private readonly LabelledSample[] _samples;
    private readonly LabelledCompound[] _compounds;
    private readonly List<(double Mz, double Rt, string Name, bool IsInFullyLabelled)> _others = [];
    private readonly List<FormulaCompound> _formulas = [];
    private Random _random;

    public IsotopeLabelAlignment(LabelledSample[] samples, params LabelledCompound[] compounds) {
        _samples = samples;
        _compounds = compounds;
        Parameter = new MsdialLcmsParameter
        {
            MachineCategory = MachineCategory.LCMS,
            IonMode = IonMode.Positive,
            TrackingIsotopeLabels = true,
            NonLabeledReferenceID = Array.IndexOf(samples, LabelledSample.Unlabelled),
            FileID_AnalysisFileType = samples.Select((_, id) => id).ToDictionary(id => id, _ => AnalysisFileType.Sample),
            FileID_ClassName = samples.Select((sample, id) => (sample, id)).ToDictionary(pair => pair.id, pair => pair.sample.ToString()),
        };
    }

    public MsdialLcmsParameter Parameter { get; }

    public AlignmentResultContainer Result { get; private set; }
    public PeakAligner Aligner { get; private set; }

    public IsotopeLabelAlignment WithFullyLabelledReference() {
        Parameter.SetFullyLabeledReferenceFile = true;
        Parameter.FullyLabeledReferenceID = Array.IndexOf(_samples, LabelledSample.FullyLabelled);
        return this;
    }

    /// <summary>Adds an ion of its own, detected in every file, and annotated in them when it has a name.</summary>
    public IsotopeLabelAlignment WithOtherIon(double mz, double rt, string name = null, bool isInFullyLabelled = true) {
        _others.Add((mz, rt, name, isInFullyLabelled));
        return this;
    }

    /// <summary>
    /// Adds compounds whose peaks are calculated from their formulas, with small errors of m/z, retention time and height.
    /// In a partly labelled file half of the atoms of the label are heavy, in a fully labelled one 99 %.
    /// </summary>
    public IsotopeLabelAlignment WithCompounds(int seed, params FormulaCompound[] compounds) {
        _random = new Random(seed);
        _formulas.AddRange(compounds);
        return this;
    }

    public string Label => Parameter.IsotopeTrackingDictionary.IsotopeElements[Parameter.IsotopeTrackingDictionary.SelectedID].ElementName;

    /// <summary>The row nearest to an ion of a compound added by <see cref="WithCompounds"/>, or null when there is none.</summary>
    public AlignmentSpotProperty Nearest(FormulaCompound compound, double mz) => Result.AlignmentSpotProperties
        .Where(spot => Math.Abs(spot.MassCenter - mz) < .012 && Math.Abs(spot.TimesCenter.Value - compound.Rt) < .05)
        .OrderBy(spot => Math.Abs(spot.MassCenter - mz)).FirstOrDefault();

    /// <summary>The number of labels that the fully labelled form has in the table, when its parent is the unlabelled ion.</summary>
    public string FullyLabelled(FormulaCompound compound) => Labels(compound, compound.FullyLabelledMz(Label));

    public string Labels(FormulaCompound compound, double mz) {
        var (row, unlabelled) = (Nearest(compound, mz), Nearest(compound, compound.Mz));
        if (row is null || unlabelled is null) {
            return row is null ? "no row" : "no unlabelled row";
        }
        var parent = Result.AlignmentSpotProperties[row.PeakCharacter.IsotopeParentPeakID];
        return ReferenceEquals(parent, unlabelled) ? $"{row.PeakCharacter.IsotopeWeightNumber}"
            : ReferenceEquals(parent, row) ? "own parent" : FormattableString.Invariant($"{row.PeakCharacter.IsotopeWeightNumber} of {parent.MassCenter:F3}");
    }

    public IsotopeLabelAlignment Align() {
        Aligner = new Factory(Parameter, JoinedRows).CreatePeakAligner();
        Aligner.ProviderFactory = new EmptyDataProviderFactory();
        var files = _samples.Select((sample, id) => new AnalysisFileBean { AnalysisFileId = id, AnalysisFileName = "file" + id, AnalysisFileClass = sample.ToString(), }).ToList();
        Result = Aligner.Alignment(files, new AlignmentFileBean { FileID = 0 }, null);
        return this;
    }

    public AlignmentSpotProperty Row(LabelledCompound compound, int labels) => Row(compound.MzOf(labels), compound.Rt);

    public AlignmentSpotProperty Row(double mz, double rt) {
        return Result.AlignmentSpotProperties.SingleOrDefault(spot => Math.Abs(spot.MassCenter - mz) < 1e-4 && Math.Abs(spot.TimesCenter.Value - rt) < .5);
    }

    public bool HasRow(LabelledCompound compound, int labels) => Row(compound, labels) is not null;

    /// <summary>The rows of a compound as "number of labels in the sample: parent, number of labels in the table".</summary>
    public string Forms(LabelledCompound compound) {
        var forms = Enumerable.Range(0, compound.Labels + 1).Where(labels => HasRow(compound, labels)).Select(labels => {
            var row = Row(compound, labels);
            var parent = Result.AlignmentSpotProperties[row.PeakCharacter.IsotopeParentPeakID];
            var name = ReferenceEquals(parent, Row(compound, 0)) ? "M" : ReferenceEquals(parent, row) ? "itself" : "another";
            return $"{labels}: {name}, {row.PeakCharacter.IsotopeWeightNumber}";
        });
        return string.Join("; ", forms);
    }

    /// <summary>What <see cref="Forms"/> gives when every form is assigned to the unlabelled ion with its number of labels.</summary>
    public static string Assigned(params int[] labels) => string.Join("; ", labels.Select(label => $"{label}: M, {label}"));

    /// <summary>Every row with the values that the tables show.</summary>
    public string[] Table() {
        return Result.AlignmentSpotProperties.Select(spot => FormattableString.Invariant(
            $"{spot.AlignmentID} {spot.MassCenter:F4} {spot.TimesCenter.Value:F2} file {spot.RepresentativeFileID} parent {spot.PeakCharacter.IsotopeParentPeakID} weight {spot.PeakCharacter.IsotopeWeightNumber} '{spot.Name}' {spot.AdductType.AdductIonName} {spot.HeightAverage:F0}")).ToArray();
    }

    private List<AlignmentSpotProperty> JoinedRows() {
        var peakIds = new int[_samples.Length];
        var rows = new List<AlignmentSpotProperty>();
        foreach (var compound in _compounds) {
            var parents = new int[_samples.Length];
            for (int labels = 0; labels <= compound.Labels + 1; labels++) {
                var heights = _samples.Select(sample => Height(sample, compound, labels)).ToArray();
                if (heights.All(height => height <= 0)) continue;
                var cells = new List<AlignmentChromPeakFeature>();
                for (int file = 0; file < _samples.Length; file++) {
                    var isIsotope = heights[file] > 0 && labels > 0 && Height(_samples[file], compound, labels - 1) > heights[file];
                    var cell = Cell(file, compound.MzOf(labels), compound.Rt, heights[file], peakIds);
                    if (!isIsotope) parents[file] = cell.PeakID;
                    var fallingSince = labels;
                    while (fallingSince > 0 && Height(_samples[file], compound, fallingSince - 1) > Height(_samples[file], compound, fallingSince)) fallingSince--;
                    cell.PeakCharacter.IsotopeWeightNumber = isIsotope ? labels - fallingSince : 0;
                    cell.PeakCharacter.IsotopeParentPeakID = parents[file];
                    if (heights[file] > 0 && compound.FilesWithMsms.Contains(file)) cell.MS2RawSpectrumID2CE = new Dictionary<int, double> { [cell.PeakID] = 20d, };
                    if (labels == compound.AnnotatedForm && heights[file] > 0 && compound.Annotated.TryGetValue(file, out var score)) Annotate(cell, compound, score);
                    cells.Add(cell);
                }
                rows.Add(Joined(rows.Count, cells));
            }
        }
        foreach (var (mz, rt, name, isInFullyLabelled) in _others) {
            var cells = _samples.Select((sample, file) => Cell(file, mz, rt, isInFullyLabelled || sample != LabelledSample.FullyLabelled ? 3e4 : 0, peakIds)).ToList();
            if (name is not null) cells.ForEach(cell => Annotate(cell, new LabelledCompound(name, mz, rt, 0, new Formula(5, 9, 1, 3, 0, 0, 0, 0, 0, 0, 0)), .8f));
            rows.Add(Joined(rows.Count, cells));
        }
        foreach (var row in JoinPeaks(_formulas.SelectMany(PeaksOf), peakIds)) {
            rows.Add(Joined(rows.Count, row));
        }
        return rows;
    }

    private IEnumerable<(int File, double Mz, double Rt, double Height, FormulaCompound Compound)> PeaksOf(FormulaCompound compound) {
        for (int file = 0; file < _samples.Length; file++) {
            var enrichment = _samples[file] switch { LabelledSample.Unlabelled => 0, LabelledSample.PartlyLabelled => .5, _ => .99, };
            var rt = compound.Rt + Error(.005);
            foreach (var (mz, height) in compound.Peaks(Label, enrichment)) {
                yield return (file, mz * (1 + Error(1.5e-6)), rt + Error(.003), height * (1 + Error(.05)), compound);
            }
        }
    }

    private double Error(double standardDeviation) {
        return standardDeviation * Math.Sqrt(-2 * Math.Log(1 - _random.NextDouble())) * Math.Cos(2 * Math.PI * _random.NextDouble());
    }

    /// <summary>Puts each peak in the row of the highest peak within the tolerances of the alignment.</summary>
    private List<List<AlignmentChromPeakFeature>> JoinPeaks(IEnumerable<(int File, double Mz, double Rt, double Height, FormulaCompound Compound)> peaks, int[] peakIds) {
        var rows = new List<(double Mz, double Rt, AlignmentChromPeakFeature[] Cells)>();
        foreach (var peak in peaks.OrderByDescending(peak => peak.Height)) {
            var row = rows
                .Where(r => Math.Abs(r.Mz - peak.Mz) < Parameter.Ms1AlignmentTolerance && Math.Abs(r.Rt - peak.Rt) < Parameter.RetentionTimeAlignmentTolerance && r.Cells[peak.File] is null)
                .OrderBy(r => Math.Abs(r.Mz - peak.Mz)).FirstOrDefault();
            if (row.Cells is null) {
                row = (peak.Mz, peak.Rt, new AlignmentChromPeakFeature[_samples.Length]);
                rows.Add(row);
            }
            var cell = Cell(peak.File, peak.Mz, peak.Rt, peak.Height, peakIds);
            cell.PeakCharacter.IsotopeWeightNumber = 0;
            cell.PeakCharacter.IsotopeParentPeakID = cell.PeakID;
            if (peak.Compound.IsIdentified && _samples[peak.File] == LabelledSample.Unlabelled && Math.Abs(peak.Mz - peak.Compound.Mz) < .005) {
                Annotate(cell, new LabelledCompound(peak.Compound.Name, peak.Mz, peak.Rt, 0, peak.Compound.Formula) { Adduct = peak.Compound.Adduct, }, .8f);
            }
            row.Cells[peak.File] = cell;
        }
        return rows.Select(row => row.Cells.Select((cell, file) => cell ?? Cell(file, row.Mz, row.Rt, 0, peakIds)).ToList()).ToList();
    }

    private static double Height(LabelledSample sample, LabelledCompound compound, int labels) {
        switch (sample) {
            case LabelledSample.Unlabelled:
                return labels switch { 0 => 1e6, 1 => 1e5, 2 => 1e4, _ => 0, };
            case LabelledSample.PartlyLabelled:
                return labels <= compound.PartlyLabelledForms ? 4e5 * Math.Pow(.8, labels) : 0;
            default:
                return labels == compound.Labels ? 9e5 : labels == compound.Labels - 1 ? 9e4 : labels == compound.Labels + 1 ? compound.BeyondFullyLabelled : 0;
        }
    }

    /// <summary>A peak of the file, or, without height, the noise that the gap filling reads there.</summary>
    private static AlignmentChromPeakFeature Cell(int file, double mz, double rt, double height, int[] peakIds) {
        var id = height > 0 ? peakIds[file]++ : -2;
        return new AlignmentChromPeakFeature
        {
            FileID = file,
            FileName = "file" + file,
            MasterPeakID = id,
            PeakID = id,
            Mass = mz,
            IonMode = IonMode.Positive,
            PeakHeightTop = height > 0 ? height : 100,
            PeakAreaAboveZero = height > 0 ? height * 5 : 500,
            ChromXsLeft = new ChromXs(rt - .1),
            ChromXsTop = new ChromXs(rt),
            ChromXsRight = new ChromXs(rt + .1),
            PeakCharacter = new IonFeatureCharacter { AdductType = AdductIon.GetAdductIon("[M+H]+"), Charge = 1, },
        };
    }

    private static void Annotate(AlignmentChromPeakFeature cell, LabelledCompound compound, float score) {
        cell.Name = compound.IsReferenceMatched ? compound.Name : "w/o MS2: " + compound.Name;
        cell.Formula = compound.Formula;
        cell.Ontology = "Class of " + compound.Name;
        cell.SMILES = "C";
        cell.InChIKey = "KEY-" + compound.Name;
        cell.PeakCharacter.AdductType = AdductIon.GetAdductIon(compound.Adduct);
        cell.MatchResults.AddResult(new MsScanMatchResult
        {
            Name = compound.Name,
            InChIKey = cell.InChIKey,
            AnnotatorID = IsotopeLabelEvaluator.Annotator,
            Source = SourceType.MspDB,
            LibraryID = 0,
            Priority = 1,
            TotalScore = score,
            IsPrecursorMzMatch = true,
            IsSpectrumMatch = compound.IsReferenceMatched,
            IsReferenceMatched = compound.IsReferenceMatched,
            IsAnnotationSuggested = !compound.IsReferenceMatched,
        });
    }

    private static AlignmentSpotProperty Joined(int id, List<AlignmentChromPeakFeature> cells) {
        return new AlignmentSpotProperty
        {
            MasterAlignmentID = id,
            AlignmentID = id,
            AlignedPeakProperties = cells,
            AlignmentDriftSpotFeatures = [],
        };
    }

    private sealed class Factory(MsdialLcmsParameter parameter, Func<List<AlignmentSpotProperty>> rows) : AlignmentProcessFactory(parameter, new IupacDatabase())
    {
        public override IAlignmentRefiner CreateAlignmentRefiner() => new LcmsAlignmentRefiner(parameter, Iupac, new MsScanMatchResultEvaluator(null), null);
        public override DataAccessor CreateDataAccessor() => new NoDataAccessor();
        public override IGapFiller CreateGapFiller() => new FilledAlready();
        public override PeakAligner CreatePeakAligner() => new(this, null);
        public override IPeakJoiner CreatePeakJoiner() => new Joiner(rows);
    }

    private sealed class Joiner(Func<List<AlignmentSpotProperty>> rows) : IPeakJoiner
    {
        public List<AlignmentSpotProperty> Join(IReadOnlyList<AnalysisFileBean> analysisFiles, int referenceId, DataAccessor accessor) => rows();
    }

    private sealed class FilledAlready : IGapFiller
    {
        public bool NeedsGapFill(AlignmentSpotProperty spot, AnalysisFileBean analysisFile) => false;
        public void GapFill(Ms1Spectra ms1Spectra, RawSpectra rawSpectra, IReadOnlyList<RawSpectrum> spectra, AlignmentSpotProperty spot, int fileID) => throw new NotSupportedException();
    }

    private sealed class NoDataAccessor : DataAccessor
    {
        public override ChromatogramPeakInfo AccumulateChromatogram(AlignmentChromPeakFeature peak, AlignmentSpotProperty spot, Ms1Spectra ms1Spectra, float ms1MassTolerance) => new(-1, null, -1, -1, -1);
        public override List<IMSScanProperty> GetMSScanProperties(AnalysisFileBean analysisFile) => [];
    }

    private sealed class EmptyDataProviderFactory : IDataProviderFactory<AnalysisFileBean>, IDataProvider
    {
        private static readonly ReadOnlyCollection<RawSpectrum> None = new List<RawSpectrum>().AsReadOnly();

        public IDataProvider Create(AnalysisFileBean source) => this;
        public ReadOnlyCollection<RawSpectrum> LoadMs1Spectrums() => None;
        public ReadOnlyCollection<RawSpectrum> LoadMsNSpectrums(int level) => None;
        public ReadOnlyCollection<RawSpectrum> LoadMsSpectrums() => None;
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMs1SpectrumsAsync(CancellationToken token) => Task.FromResult(None);
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsNSpectrumsAsync(int level, CancellationToken token) => Task.FromResult(None);
        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsSpectrumsAsync(CancellationToken token) => Task.FromResult(None);
    }
}

internal static class IsotopeLabelEvaluator
{
    public const string Annotator = "library";
}
