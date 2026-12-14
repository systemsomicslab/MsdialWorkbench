using CompMs.App.Msdial.Model.Chart;
using CompMs.App.Msdial.Model.Information;
using CompMs.Common.Components;
using CompMs.CommonMVVM;
using CompMs.CommonMVVM.Common;
using CompMs.Graphics.AxisManager;
using CompMs.Graphics.AxisManager.Generic;
using CompMs.Graphics.Base;
using CompMs.Graphics.Core.Base;
using CompMs.Graphics.Design;
using Reactive.Bindings;
using Reactive.Bindings.Extensions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Windows.Media;

namespace CompMs.App.Msdial.ViewModel.Chart;

/// <summary>A window that draws every MS2 spectrum of the selected peak or alignment spot as tiles.</summary>
internal sealed class Ms2SpectrumListViewModel : ViewModelBase, IDialogPropertiesViewModel
{
    private readonly Ms2SpectrumListModel _model;
    private readonly SerialDisposable _axes = new SerialDisposable();
    private readonly SerialDisposable _enlargedAxes = new SerialDisposable();
    private string? _enlargedTitle;

    public Ms2SpectrumListViewModel(Ms2SpectrumListModel model) {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        Disposables.Add(model);
        Disposables.Add(_axes);
        Disposables.Add(_enlargedAxes);

        Title = model.Title;
        Header = model.Header;
        Summary = model.Summary;
        IsLoading = model.IsLoading;
        ShowEmpty = model.ShowEmpty;
        ReferenceMode = model.ReferenceMode;
        HasReference = model.HasReference;
        GroupByClass = model.GroupByClass;
        Candidates = model.Candidates;
        SelectedCandidate = model.SelectedCandidate;
        HasCandidates = model.HasCandidates;
        ShowEmptyLabel = $"Show {model.Unit} without MS2";
        AxisType = model.AxisType;
        CanGroupByClass = model.Items.Select(items => items.Any(item => item.Group is not null))
            .ToReadOnlyReactivePropertySlim()
            .AddTo(Disposables);

        var layout = model.VisibleItems
            .CombineLatest(model.MassRange, model.Reference, model.ReferenceMode, model.AxisType, model.GroupByClass, model.ReferenceName, CreateLayout)
            .Publish();
        Tiles = layout.Select(l => l.Tiles).ToReadOnlyReactivePropertySlim<IReadOnlyList<Ms2SpectrumListTileViewModel>>([]).AddTo(Disposables);
        ReferenceTile = layout.Select(l => l.Reference).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        Groups = layout.Select(l => l.Groups).ToReadOnlyReactivePropertySlim<IReadOnlyList<Ms2SpectrumListGroupViewModel>>([]).AddTo(Disposables);
        DisplayedTiles = layout.Select(l => l.Displayed).ToReadOnlyReactivePropertySlim<IReadOnlyList<Ms2SpectrumListTileViewModel>>([]).AddTo(Disposables);
        layout.Connect().AddTo(Disposables);
        IsEmpty = model.IsLoading.CombineLatest(Tiles, (loading, tiles) => !loading && tiles.Count == 0)
            .ToReadOnlyReactivePropertySlim()
            .AddTo(Disposables);
        EnlargedTile = new ReactivePropertySlim<Ms2SpectrumListTileViewModel?>().AddTo(Disposables);
        // A reloaded list keeps the enlarged spectrum when the same sample or scan is still there.
        // The list is briefly empty while the next spot loads, so the title is forgotten only when a list with spectra lacks it.
        DisplayedTiles.Subscribe(tiles => {
            if (_enlargedTitle is null) {
                return;
            }
            var match = tiles.FirstOrDefault(tile => tile.Title == _enlargedTitle);
            EnlargedTile.Value = match;
            if (match is null && tiles.Count > 0) {
                _enlargedTitle = null;
            }
        }).AddTo(Disposables);
        IsEnlarged = EnlargedTile.Select(tile => tile is not null).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        // The enlarged chart is much wider than a tile. Axis margins are in pixels, so it gets axes of its own
        // instead of sharing the tiles' axes, which would then be laid out for the wrong size.
        EnlargedChart = EnlargedTile.Select(CreateEnlargedChart).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        EnlargedPosition = EnlargedTile.Select(tile => tile is null ? string.Empty : $"{IndexOf(tile) + 1} / {DisplayedTiles.Value.Count}")
            .ToReadOnlyReactivePropertySlim(string.Empty)
            .AddTo(Disposables);
        EnlargeCommand = new ReactiveCommand<Ms2SpectrumListTileViewModel?>()
            .WithSubscribe(Enlarge)
            .AddTo(Disposables);
        CloseEnlargedCommand = IsEnlarged.ToReactiveCommand()
            .WithSubscribe(() => Enlarge(null))
            .AddTo(Disposables);
        ShowNextCommand = IsEnlarged.ToReactiveCommand()
            .WithSubscribe(() => Step(1))
            .AddTo(Disposables);
        ShowPreviousCommand = IsEnlarged.ToReactiveCommand()
            .WithSubscribe(() => Step(-1))
            .AddTo(Disposables);

        EmptyMessage = model.Error.CombineLatest(model.Items, (error, items) => error ?? (items.Count == 0 ? "No MS2 spectrum to show." : $"None of the {model.Unit} has an MS2 spectrum. Check \"{ShowEmptyLabel}\" to list them all."))
            .ToReadOnlyReactivePropertySlim(string.Empty)
            .AddTo(Disposables);
    }

    public string Title { get; }
    string? IDialogPropertiesViewModel.Title => Title;
    double? IDialogPropertiesViewModel.Width => 1640d;
    double? IDialogPropertiesViewModel.Height => 900d;
    public string ShowEmptyLabel { get; }
    public ReadOnlyReactivePropertySlim<string> Header { get; }
    public ReadOnlyReactivePropertySlim<string> Summary { get; }
    public ReadOnlyReactivePropertySlim<bool> IsLoading { get; }
    public ReactivePropertySlim<bool> ShowEmpty { get; }

    /// <summary>Whether the reference is drawn once on its own, under every spectrum, or not at all.</summary>
    public ReactivePropertySlim<Ms2SpectrumReferenceMode> ReferenceMode { get; }
    public IReadOnlyList<Ms2SpectrumReferenceMode> ReferenceModes { get; } = (Ms2SpectrumReferenceMode[])Enum.GetValues(typeof(Ms2SpectrumReferenceMode));
    public ReadOnlyReactivePropertySlim<bool> HasReference { get; }
    /// <summary>The reference candidates of the annotation; choosing one shows its reference here and in the main window.</summary>
    public ReadOnlyReactivePropertySlim<IReadOnlyList<ReferedReference>> Candidates { get; }
    public IReactiveProperty<ReferedReference?> SelectedCandidate { get; }
    public ReadOnlyReactivePropertySlim<bool> HasCandidates { get; }

    /// <summary>Whether the spectra are drawn in one group for each class of samples.</summary>
    public ReactivePropertySlim<bool> GroupByClass { get; }
    /// <summary>Whether the spectra come from samples with classes; the MS2 scans of a peak have none.</summary>
    public ReadOnlyReactivePropertySlim<bool> CanGroupByClass { get; }

    /// <summary>How the vertical axes are drawn; it follows the main MS/MS view until changed here.</summary>
    public ReactivePropertySlim<Ms2SpectrumAxisType> AxisType { get; }
    public IReadOnlyList<Ms2SpectrumAxisType> AxisTypes { get; } = (Ms2SpectrumAxisType[])Enum.GetValues(typeof(Ms2SpectrumAxisType));

    /// <summary>How many tiles a row holds; they share the width of the window, and a narrow window holds fewer.</summary>
    public const int Columns = 3;
    /// <summary>The narrowest a tile gets before a row holds one tile fewer.</summary>
    public const double MinimumTileWidth = 320d;
    /// <summary>Height over width of a tile, enough for the title, the detail and a readable spectrum.</summary>
    public const double TileAspectRatio = .625d;
    /// <summary>
    /// Height over width of a tile drawn with the reference under it. Its two panes share the height,
    /// so the tile is taller, and each pane gets about as much room as the spectrum of a single tile.
    /// </summary>
    public const double MirroredTileAspectRatio = 1d;

    /// <summary>The measured spectra, in the order they are drawn.</summary>
    public ReadOnlyReactivePropertySlim<IReadOnlyList<Ms2SpectrumListTileViewModel>> Tiles { get; }
    /// <summary>The reference drawn as a spectrum of its own; null unless <see cref="ReferenceMode"/> asks for it and there is one.</summary>
    public ReadOnlyReactivePropertySlim<Ms2SpectrumListTileViewModel?> ReferenceTile { get; }
    /// <summary>What the window draws: the reference first, then the spectra, in one group or one for each class.</summary>
    public ReadOnlyReactivePropertySlim<IReadOnlyList<Ms2SpectrumListGroupViewModel>> Groups { get; }
    /// <summary>Every spectrum drawn, the reference included, in order; the arrows of the enlarged view step through them.</summary>
    public ReadOnlyReactivePropertySlim<IReadOnlyList<Ms2SpectrumListTileViewModel>> DisplayedTiles { get; }
    public ReadOnlyReactivePropertySlim<bool> IsEmpty { get; }
    public ReadOnlyReactivePropertySlim<string> EmptyMessage { get; }

    /// <summary>The spectrum drawn large over the tiles; null while the tiles are shown.</summary>
    public ReactivePropertySlim<Ms2SpectrumListTileViewModel?> EnlargedTile { get; }
    public ReadOnlyReactivePropertySlim<bool> IsEnlarged { get; }
    /// <summary>What the enlarged chart draws: the enlarged spectrum with axes of its own.</summary>
    public ReadOnlyReactivePropertySlim<Ms2SpectrumListTileViewModel?> EnlargedChart { get; }
    /// <summary>Where the enlarged spectrum is among the tiles, such as "2 / 12".</summary>
    public ReadOnlyReactivePropertySlim<string> EnlargedPosition { get; }
    public ReactiveCommand<Ms2SpectrumListTileViewModel?> EnlargeCommand { get; }
    public ReactiveCommand CloseEnlargedCommand { get; }
    public ReactiveCommand ShowNextCommand { get; }
    public ReactiveCommand ShowPreviousCommand { get; }

    /// <summary>
    /// How many tiles a row holds in the given width: <see cref="Columns"/>, or fewer when the tiles would get narrower
    /// than <see cref="MinimumTileWidth"/>, and at least one.
    /// </summary>
    internal static int FitColumns(double availableWidth) {
        var most = double.IsNaN(availableWidth) || availableWidth <= 0d ? Columns : (int)Math.Floor(availableWidth / MinimumTileWidth);
        return Math.Max(1, Math.Min(Columns, most));
    }

    /// <summary>The space around each tile: its margin on both sides.</summary>
    public const double TileSpacing = 8d;

    /// <summary>
    /// The size of a tile when the tiles of a row share <paramref name="availableWidth"/>.
    /// The tiles fill the row, so they grow and shrink with the window; a row holds fewer of them when they would get too narrow.
    /// </summary>
    internal static (double Width, double Height) GetTileSize(double availableWidth, bool mirrored = false) {
        var ratio = mirrored ? MirroredTileAspectRatio : TileAspectRatio;
        if (double.IsNaN(availableWidth) || double.IsInfinity(availableWidth) || availableWidth <= 0d) {
            var fallback = MinimumTileWidth * 1.5d;
            return (fallback, Math.Round(fallback * ratio));
        }
        var fitted = FitColumns(availableWidth);
        // Rounded down, so the tiles of a row never add up to more than the row.
        var width = Math.Max(Math.Floor(availableWidth / fitted - TileSpacing), 1d);
        return (width, Math.Round(Math.Max(width, MinimumTileWidth * .75d) * ratio));
    }

    private void Enlarge(Ms2SpectrumListTileViewModel? tile) {
        _enlargedTitle = tile?.Title;
        EnlargedTile.Value = tile;
    }

    private int IndexOf(Ms2SpectrumListTileViewModel tile) {
        var tiles = DisplayedTiles.Value;
        for (int i = 0; i < tiles.Count; i++) {
            if (ReferenceEquals(tiles[i], tile)) {
                return i;
            }
        }
        return -1;
    }

    /// <summary>Moves the enlarged spectrum to the next or previous tile, wrapping around at either end.</summary>
    private void Step(int delta) {
        var tiles = DisplayedTiles.Value;
        if (EnlargedTile.Value is not { } current || tiles.Count == 0) {
            return;
        }
        var index = IndexOf(current);
        var next = ((index < 0 ? 0 : index + delta) % tiles.Count + tiles.Count) % tiles.Count;
        Enlarge(tiles[next]);
    }

    private Layout CreateLayout(IReadOnlyList<Ms2SpectrumListItem> items, (double Minimum, double Maximum) massRange, MsSpectrum? reference, Ms2SpectrumReferenceMode referenceMode, Ms2SpectrumAxisType axisType, bool groupByClass, string referenceName) {
        var disposables = new CompositeDisposable();
        // One horizontal axis for every tile: zooming one tile zooms them all, so peaks stay in line.
        var horizontalAxis = CreateHorizontalAxis(massRange);
        disposables.Add(horizontalAxis);
        var hasReference = reference?.HasSpectrum ?? false;
        // As a mirror, the reference gets a lower pane under every spectrum that meets it at the m/z axis.
        var mirroredReference = referenceMode == Ms2SpectrumReferenceMode.Mirror && hasReference ? reference : null;
        var referenceAxis = CreateVerticalAxis(axisType, mirroredReference);
        disposables.Add((IDisposable)referenceAxis);

        var groups = Ms2SpectrumList.Group(items, item => item.Group, groupByClass);
        var tileGroups = groups
            .Select(g => (g.Name, Tiles: (IReadOnlyList<Ms2SpectrumListTileViewModel>)g.Items.Select(item => CreateTile(item, massRange, horizontalAxis, mirroredReference, referenceAxis, axisType, disposables, similarity: Ms2SpectrumSimilarity.Calculate(item.Spectrum, reference, _model.Ms2Tolerance))).ToList()))
            .ToList();
        var tiles = tileGroups.SelectMany(g => g.Tiles).ToList();

        // As a panel, the reference is drawn once, ahead of the spectra.
        Ms2SpectrumListTileViewModel? referenceTile = null;
        if (referenceMode == Ms2SpectrumReferenceMode.Panel && hasReference) {
            var item = new Ms2SpectrumListItem(referenceName, $"Reference spectrum, {reference!.Spectrum.Count} peaks", false, reference.Spectrum);
            referenceTile = CreateTile(item, massRange, horizontalAxis, null, referenceAxis, axisType, disposables, isReference: true);
        }

        var displayGroups = new List<Ms2SpectrumListGroupViewModel>();
        if (groupByClass) {
            if (referenceTile is not null) {
                displayGroups.Add(new Ms2SpectrumListGroupViewModel(Ms2SpectrumListGroupViewModel.ReferenceGroupName, [referenceTile]));
            }
            displayGroups.AddRange(tileGroups.Select(g => new Ms2SpectrumListGroupViewModel(g.Name, g.Tiles)));
        }
        else if (referenceTile is not null || tiles.Count > 0) {
            displayGroups.Add(new Ms2SpectrumListGroupViewModel(null, referenceTile is null ? tiles : [referenceTile, .. tiles]));
        }
        _axes.Disposable = disposables;
        return new Layout(tiles, referenceTile, displayGroups);
    }

    private sealed class Layout
    {
        public Layout(IReadOnlyList<Ms2SpectrumListTileViewModel> tiles, Ms2SpectrumListTileViewModel? reference, IReadOnlyList<Ms2SpectrumListGroupViewModel> groups) {
            Tiles = tiles;
            Reference = reference;
            Groups = groups;
            Displayed = groups.SelectMany(g => g.Tiles).ToList();
        }

        public IReadOnlyList<Ms2SpectrumListTileViewModel> Tiles { get; }
        public Ms2SpectrumListTileViewModel? Reference { get; }
        public IReadOnlyList<Ms2SpectrumListGroupViewModel> Groups { get; }
        public IReadOnlyList<Ms2SpectrumListTileViewModel> Displayed { get; }
    }

    private Ms2SpectrumListTileViewModel? CreateEnlargedChart(Ms2SpectrumListTileViewModel? tile) {
        if (tile is null) {
            _enlargedAxes.Disposable = null;
            return null;
        }
        var disposables = new CompositeDisposable();
        var horizontalAxis = CreateHorizontalAxis(tile.MassRange);
        disposables.Add(horizontalAxis);
        var referenceAxis = CreateVerticalAxis(tile.AxisType, tile.MirroredReference);
        disposables.Add((IDisposable)referenceAxis);
        var chart = CreateTile(tile.Item, tile.MassRange, horizontalAxis, tile.MirroredReference, referenceAxis, tile.AxisType, disposables, tile.IsReference, tile.Similarity);
        _enlargedAxes.Disposable = disposables;
        return chart;
    }

    private static Ms2SpectrumListTileViewModel CreateTile(Ms2SpectrumListItem item, (double Minimum, double Maximum) massRange, ContinuousAxisManager<double> horizontalAxis, MsSpectrum? mirroredReference, IAxisManager<double> referenceAxis, Ms2SpectrumAxisType axisType, CompositeDisposable disposables, bool isReference = false, Ms2SpectrumSimilarity? similarity = null) {
        // Like the main MS/MS view, each spectrum gets its own vertical axis over its own intensities.
        var verticalAxis = CreateVerticalAxis(axisType, item.Spectrum);
        disposables.Add((IDisposable)verticalAxis);
        return new Ms2SpectrumListTileViewModel(item, massRange, horizontalAxis, verticalAxis, referenceAxis, mirroredReference, axisType, Ms2SpectrumList.GetAxisTitle(axisType), isReference, similarity);
    }

    /// <summary>Margins in pixels, as in the main MS/MS view, leave room for the m/z labels of the outermost peaks.</summary>
    internal static ContinuousAxisManager<double> CreateHorizontalAxis((double Minimum, double Maximum) massRange) {
        return new ContinuousAxisManager<double>(massRange.Minimum, massRange.Maximum, new ConstantMargin(HorizontalMarginPixels));
    }

    internal const double HorizontalMarginPixels = 40d;
    /// <summary>Room above the base peak for its m/z label.</summary>
    internal const double TopMarginPixels = 30d;

    /// <summary>The same kinds of vertical axis as the main MS/MS view offers, over the intensities of one spectrum.</summary>
    internal static IAxisManager<double> CreateVerticalAxis(Ms2SpectrumAxisType type, MsSpectrum? spectrum) {
        var (min, max) = Ms2SpectrumList.GetIntensityRange(spectrum);
        var margin = new ConstantMargin(0d, TopMarginPixels);
        switch (type) {
            case Ms2SpectrumAxisType.Absolute:
                return new ContinuousAxisManager<double>(0d, max, margin, new AxisRange(0d, 0d)) { LabelType = LabelType.Standard };
            case Ms2SpectrumAxisType.Log10:
                // Drawn from intensity 1 up, as in the main view, so that the weakest peaks still show.
                return new LogScaleAxisManager<double>(Math.Max(min, 1d), Math.Max(max, 10d), margin, 1d, 1d) { LabelType = LabelType.Percent };
            case Ms2SpectrumAxisType.Sqrt:
                return new SqrtAxisManager(0d, max, margin, new AxisRange(0d, 0d)) { LabelType = LabelType.Percent };
            case Ms2SpectrumAxisType.Relative:
            default:
                return new ContinuousAxisManager<double>(0d, max, margin, new AxisRange(0d, 0d)) { LabelType = LabelType.Percent };
        }
    }
}

internal sealed class Ms2SpectrumListTileViewModel
{
    private static readonly IBrushMapper MeasuredBrush = new ConstantBrushMapper(Brushes.Blue);
    private static readonly IBrushMapper ReferenceBrush = new ConstantBrushMapper(Brushes.Red);

    public Ms2SpectrumListTileViewModel(Ms2SpectrumListItem item, (double Minimum, double Maximum) massRange, IAxisManager<double> horizontalAxis, IAxisManager<double> verticalAxis, IAxisManager<double> referenceVerticalAxis, MsSpectrum? mirroredReference, Ms2SpectrumAxisType axisType, string verticalTitle, bool isReference = false, Ms2SpectrumSimilarity? similarity = null) {
        Item = item;
        IsReference = isReference;
        Similarity = similarity;
        // Each spectrum is scored against the reference of the annotation, as the annotation is.
        ScoreText = similarity?.Describe();
        ScoreLevel = similarity is null ? null : GetScoreLevel(similarity.DotProduct);
        // The reference is drawn red, as in the main MS/MS view.
        LineBrush = isReference ? ReferenceBrush : MeasuredBrush;
        MassRange = massRange;
        MirroredReference = mirroredReference;
        Title = item.Title;
        Detail = item.Detail;
        CollisionEnergy = item.CollisionEnergy;
        IsRepresentative = item.IsRepresentative;
        HasSpectrum = item.HasSpectrum;
        Peaks = item.Spectrum.Spectrum;
        ReferencePeaks = mirroredReference?.Spectrum ?? [];
        HorizontalAxis = horizontalAxis;
        VerticalAxis = verticalAxis;
        ReferenceVerticalAxis = referenceVerticalAxis;
        IsMirrored = mirroredReference is not null;
        AxisType = axisType;
        VerticalTitle = verticalTitle;
    }

    internal Ms2SpectrumListItem Item { get; }
    internal (double Minimum, double Maximum) MassRange { get; }
    /// <summary>The reference drawn under the spectrum; null when it is not shown.</summary>
    internal MsSpectrum? MirroredReference { get; }

    public string Title { get; }
    public string Detail { get; }
    /// <summary>"CE 35 eV" or "CE n/a", shown as a badge next to the title; null where there is no MS2.</summary>
    public string? CollisionEnergy { get; }
    public bool IsCollisionEnergyKnown => CollisionEnergy is not null && CollisionEnergy != Ms2SpectrumList.UnknownCollisionEnergy;
    public bool IsRepresentative { get; }
    /// <summary>Whether this is the reference spectrum drawn on its own, ahead of the measured ones.</summary>
    public bool IsReference { get; }
    /// <summary>How alike the spectrum and the reference are; null without a reference or without peaks.</summary>
    public Ms2SpectrumSimilarity? Similarity { get; }
    /// <summary>"Dot 945  Rev 969  Matched 83%"; null when not scored.</summary>
    public string? ScoreText { get; }
    /// <summary>"High", "Medium" or "Low" by the dot product, to color the scores; null when not scored.</summary>
    public string? ScoreLevel { get; }
    /// <summary>The dot products from which the scores are colored green, and amber; below, red.</summary>
    public const double HighScore = .8d;
    public const double MediumScore = .6d;

    internal static string GetScoreLevel(double dotProduct) => dotProduct >= HighScore ? "High" : dotProduct >= MediumScore ? "Medium" : "Low";
    public IBrushMapper LineBrush { get; }
    public bool HasSpectrum { get; }
    public List<SpectrumPeak> Peaks { get; }
    /// <summary>The reference spectrum, drawn downward in the lower pane when <see cref="IsMirrored"/>.</summary>
    public List<SpectrumPeak> ReferencePeaks { get; }
    /// <summary>Whether the reference is drawn under the spectrum.</summary>
    public bool IsMirrored { get; }
    public IAxisManager<double> ReferenceVerticalAxis { get; }
    public IAxisManager<double> HorizontalAxis { get; }
    public IAxisManager<double> VerticalAxis { get; }
    public Ms2SpectrumAxisType AxisType { get; }
    public string VerticalTitle { get; }
}

/// <summary>Spectra drawn together under one heading, such as the samples of one class.</summary>
internal sealed class Ms2SpectrumListGroupViewModel
{
    public const string ReferenceGroupName = "Reference";

    public Ms2SpectrumListGroupViewModel(string? name, IReadOnlyList<Ms2SpectrumListTileViewModel> tiles) {
        Name = name;
        Tiles = tiles;
        Heading = name is null ? string.Empty : name == ReferenceGroupName ? name : $"{name} ({tiles.Count})";
    }

    /// <summary>The class of the group; null when the list is not grouped.</summary>
    public string? Name { get; }
    /// <summary>The heading drawn over the group, such as "QC (4)"; empty when the list is not grouped.</summary>
    public string Heading { get; }
    public bool HasHeading => Name is not null;
    public IReadOnlyList<Ms2SpectrumListTileViewModel> Tiles { get; }
}
