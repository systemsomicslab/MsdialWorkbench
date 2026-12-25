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
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Media;

namespace CompMs.App.Msdial.ViewModel.Chart;

/// <summary>A window that draws every MS2 spectrum of the selected peak or alignment spot as tiles.</summary>
internal sealed class Ms2SpectrumListViewModel : ViewModelBase, IDialogPropertiesViewModel
{
    private readonly Ms2SpectrumListModel _model;
    private readonly SerialDisposable _axes = new SerialDisposable();
    private readonly SerialDisposable _enlargedAxes = new SerialDisposable();
    private string? _enlargedTitle;
    private LinkedMassAxes? _massAxes;
    private ContinuousAxisManager<double>? _enlargedMassAxis;
    private bool _discardEnlargedZoom;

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
        TileColumns = new ReactivePropertySlim<int>(Columns).AddTo(Disposables);
        // The picker gets the candidates of a spot before the one chosen among them. A combo box handed a choice
        // missing from its list clears it, and that clearing would reach the main window, which shares the choice.
        var candidates = new ReactivePropertySlim<IReadOnlyList<ReferedReference>>([]).AddTo(Disposables);
        Candidates = candidates.ToReadOnlyReactivePropertySlim<IReadOnlyList<ReferedReference>>([]).AddTo(Disposables);
        SelectedCandidate = new ReactivePropertySlim<ReferedReference?>().AddTo(Disposables);
        model.Candidates.CombineLatest(model.SelectedCandidate, (list, chosen) => (list, chosen))
            .Subscribe(c => {
                candidates.Value = c.list;
                SelectedCandidate.Value = c.chosen is not null && c.list.Contains(c.chosen) ? c.chosen : null;
            })
            .AddTo(Disposables);
        // Only a candidate of the spot shown is passed on: never the clearing, nor a choice left from the last spot.
        SelectedCandidate
            .Where(c => c is not null && candidates.Value.Contains(c) && !ReferenceEquals(c, model.SelectedCandidate.Value))
            .Subscribe(c => model.SelectedCandidate.Value = c)
            .AddTo(Disposables);
        HasCandidates = model.HasCandidates;
        ShowEmptyLabel = $"Show {model.Unit} without MS2";
        AxisType = model.AxisType;
        CanGroupByClass = model.Items.Select(items => items.Any(item => item.Group is not null))
            .ToReadOnlyReactivePropertySlim()
            .AddTo(Disposables);

        var layout = model.VisibleItems
            .CombineLatest(model.MassRange, model.Reference, model.ReferenceMode, model.AxisType, model.GroupByClass, model.ReferenceName, model.Ms2Tolerance, CreateLayout)
            .Publish();
        Tiles = layout.Select(l => l.Tiles).ToReadOnlyReactivePropertySlim<IReadOnlyList<Ms2SpectrumListTileViewModel>>([]).AddTo(Disposables);
        ReferenceTile = layout.Select(l => l.Reference).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        Groups = layout.Select(l => l.Groups).ToReadOnlyReactivePropertySlim<IReadOnlyList<Ms2SpectrumListGroupViewModel>>([]).AddTo(Disposables);
        DisplayedTiles = layout.Select(l => l.Displayed).ToReadOnlyReactivePropertySlim<IReadOnlyList<Ms2SpectrumListTileViewModel>>([]).AddTo(Disposables);
        layout.Connect().AddTo(Disposables);
        AvailableWidth = new ReactivePropertySlim<double>(double.NaN).AddTo(Disposables);
        // Rows are made again only as the groups or the number of tiles in a row change; the tiles are kept.
        Rows = Groups.CombineLatest(
                AvailableWidth.CombineLatest(TileColumns, FitColumns).DistinctUntilChanged(),
                ToRows)
            .ToReadOnlyReactivePropertySlim<IReadOnlyList<Ms2SpectrumListRowViewModel>>([])
            .AddTo(Disposables);
        IsEmpty = model.IsLoading.CombineLatest(Tiles, (loading, tiles) => !loading && tiles.Count == 0)
            .ToReadOnlyReactivePropertySlim()
            .AddTo(Disposables);
        EnlargedTile = new ReactivePropertySlim<Ms2SpectrumListTileViewModel?>().AddTo(Disposables);
        // Tiles redrawn for a change made here keep the same sample or scan enlarged.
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
        // Another peak or spot always brings back the tiles, before they are laid out for it, and drops the zoom.
        model.IsLoading.Where(loading => loading).Subscribe(_ => CloseForAnotherTarget()).AddTo(Disposables);
        model.Items.Subscribe(_ => CloseForAnotherTarget()).AddTo(Disposables);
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
    public bool? IsNominalMass => _model.IsNominalMass;
    string? IDialogPropertiesViewModel.Title => Title;
    // Room for three tiles of a little more than the minimum width in a row.
    double? IDialogPropertiesViewModel.Width => 1200d;
    double? IDialogPropertiesViewModel.Height => 760d;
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
    /// <summary>The candidate chosen here; the main window's choice, and set there when changed here.</summary>
    public ReactivePropertySlim<ReferedReference?> SelectedCandidate { get; }
    public ReadOnlyReactivePropertySlim<bool> HasCandidates { get; }

    /// <summary>Whether the spectra are drawn in one group for each class of samples.</summary>
    public ReactivePropertySlim<bool> GroupByClass { get; }
    /// <summary>Whether the spectra come from samples with classes; the MS2 scans of a peak have none.</summary>
    public ReadOnlyReactivePropertySlim<bool> CanGroupByClass { get; }

    /// <summary>How the vertical axes are drawn; it follows the main MS/MS view until changed here.</summary>
    public ReactivePropertySlim<Ms2SpectrumAxisType> AxisType { get; }
    public IReadOnlyList<Ms2SpectrumAxisType> AxisTypes { get; } = (Ms2SpectrumAxisType[])Enum.GetValues(typeof(Ms2SpectrumAxisType));

    /// <summary>
    /// How many tiles a row holds, set with the tile size slider: fewer make larger tiles.
    /// The tiles share the width of the window, and a narrow window holds fewer.
    /// </summary>
    public ReactivePropertySlim<int> TileColumns { get; }

    /// <summary>The width the tiles of a row share, set by the view as the window is resized; NaN until it is laid out.</summary>
    public ReactivePropertySlim<double> AvailableWidth { get; }

    /// <summary>
    /// <see cref="Groups"/> cut into rows of as many tiles as a row holds, with a row for the heading of each group.
    /// The view builds only the rows scrolled into sight, so a long list opens and redraws as fast as a short one.
    /// </summary>
    public ReadOnlyReactivePropertySlim<IReadOnlyList<Ms2SpectrumListRowViewModel>> Rows { get; }

    internal static IReadOnlyList<Ms2SpectrumListRowViewModel> ToRows(IReadOnlyList<Ms2SpectrumListGroupViewModel> groups, int columns) {
        columns = Math.Max(1, columns);
        var rows = new List<Ms2SpectrumListRowViewModel>();
        foreach (var group in groups) {
            var count = (group.Tiles.Count + columns - 1) / columns;
            if (group.HasHeading) {
                rows.Add(new Ms2SpectrumListRowViewModel(group, [], isHeading: true, isLast: count == 0));
            }
            for (int i = 0; i < count; i++) {
                rows.Add(new Ms2SpectrumListRowViewModel(group, group.Tiles.Skip(i * columns).Take(columns).ToList(), isHeading: false, isLast: i == count - 1));
            }
        }
        return rows;
    }

    /// <summary>How many tiles a row holds at first.</summary>
    public const int Columns = 3;
    /// <summary>The most tiles a row can be set to hold, as many as fit at <see cref="MinimumTileWidth"/> in a wide window. The slider of the view ends here too.</summary>
    public const int MaximumColumns = 5;
    /// <summary>The narrowest a tile gets before a row holds one tile fewer.</summary>
    public const double MinimumTileWidth = 280d;
    /// <summary>The least height of a tile, so the axis title of its spectrum is not cut off; a mirrored tile is taller in proportion.</summary>
    public const double MinimumTileHeight = 250d;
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
    /// How many tiles a row holds in the given width: <paramref name="columns"/>, or fewer when the tiles would get narrower
    /// than <see cref="MinimumTileWidth"/>, and at least one.
    /// </summary>
    internal static int FitColumns(double availableWidth, int columns = Columns) {
        var wanted = Math.Max(1, Math.Min(MaximumColumns, columns));
        var most = double.IsNaN(availableWidth) || availableWidth <= 0d ? wanted : (int)Math.Floor(availableWidth / MinimumTileWidth);
        return Math.Max(1, Math.Min(wanted, most));
    }

    /// <summary>The space around each tile: its margin on both sides.</summary>
    public const double TileSpacing = 8d;

    /// <summary>
    /// The size of a tile when <paramref name="columns"/> tiles of a row share <paramref name="availableWidth"/>.
    /// The tiles fill the row, so they grow and shrink with the window; a row holds fewer of them when they would get too narrow.
    /// </summary>
    internal static (double Width, double Height) GetTileSize(double availableWidth, bool mirrored = false, int columns = Columns) {
        var ratio = mirrored ? MirroredTileAspectRatio : TileAspectRatio;
        if (double.IsNaN(availableWidth) || double.IsInfinity(availableWidth) || availableWidth <= 0d) {
            var fallback = MinimumTileWidth * 1.5d;
            return (fallback, Math.Round(fallback * ratio));
        }
        var fitted = FitColumns(availableWidth, columns);
        // Rounded down, so the tiles of a row never add up to more than the row.
        var width = Math.Max(Math.Floor(availableWidth / fitted - TileSpacing), 1d);
        // Narrow tiles get no shorter than the axis title of the spectrum needs.
        return (width, Math.Round(Math.Max(width * ratio, MinimumTileHeight * ratio / TileAspectRatio)));
    }

    private void CloseForAnotherTarget() {
        if (EnlargedTile.Value is not null || _enlargedTitle is not null) {
            _discardEnlargedZoom = true;
            Enlarge(null);
            _discardEnlargedZoom = false;
        }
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

    private Layout CreateLayout(IReadOnlyList<Ms2SpectrumListItem> items, (double Minimum, double Maximum) massRange, MsSpectrum? reference, Ms2SpectrumReferenceMode referenceMode, Ms2SpectrumAxisType axisType, bool groupByClass, string referenceName, double? ms2Tolerance) {
        var disposables = new CompositeDisposable();
        // An m/z axis for each tile, zoomed together so that peaks stay in line. A shared axis would do that too,
        // but each tile resets its axis as it is laid out, and every reset would redraw every tile.
        var massAxes = new LinkedMassAxes(massRange);
        disposables.Add(massAxes);
        _massAxes = massAxes;
        var hasReference = reference?.HasSpectrum ?? false;
        // As a mirror, the reference gets a lower pane under every spectrum that meets it at the m/z axis.
        var mirroredReference = referenceMode == Ms2SpectrumReferenceMode.Mirror && hasReference ? reference : null;

        var groups = Ms2SpectrumList.Group(items, item => item.Group, groupByClass);
        var tileGroups = groups
            .Select(g => (g.Name, Tiles: (IReadOnlyList<Ms2SpectrumListTileViewModel>)g.Items.Select(item => CreateTile(item, massRange, massAxes.Create(), mirroredReference, axisType, disposables, similarity: ms2Tolerance is double tolerance ? Ms2SpectrumSimilarity.Calculate(item.Spectrum, reference, tolerance) : null)).ToList()))
            .ToList();
        var tiles = tileGroups.SelectMany(g => g.Tiles).ToList();

        // As a panel, the reference is drawn once, ahead of the spectra.
        Ms2SpectrumListTileViewModel? referenceTile = null;
        if (referenceMode == Ms2SpectrumReferenceMode.Panel && hasReference) {
            var item = new Ms2SpectrumListItem(referenceName, $"Reference spectrum, {reference!.Spectrum.Count} peaks", false, reference.Spectrum);
            referenceTile = CreateTile(item, massRange, massAxes.Create(), null, axisType, disposables, isReference: true);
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

    /// <summary>
    /// The m/z axes of the tiles of one layout, one for each tile, so that laying out a tile redraws only that tile.
    /// Zooming one zooms them all alike, and returning one to its whole range returns them all. A tile resets its axis
    /// as it is laid out; that reset is not passed on, and the tile takes the zoom of the others.
    /// The enlarged chart starts from their zoom and hands its own back when it is closed or moves on.
    /// </summary>
    internal sealed class LinkedMassAxes : IDisposable
    {
        private readonly (double Minimum, double Maximum) _massRange;
        private readonly List<ContinuousAxisManager<double>> _axes = new List<ContinuousAxisManager<double>>();
        private readonly List<ContinuousAxisManager<double>> _owned = new List<ContinuousAxisManager<double>>();
        private readonly Dictionary<ContinuousAxisManager<double>, AxisRange> _laidOutRanges = new Dictionary<ContinuousAxisManager<double>, AxisRange>();
        private AxisRange? _zoom;
        private bool _linking;

        public LinkedMassAxes((double Minimum, double Maximum) massRange) {
            _massRange = massRange;
        }

        /// <summary>The range all are zoomed to; null when they show their whole range.</summary>
        public AxisRange? Zoom => _zoom;

        /// <summary>An axis for a tile, disposed with the others.</summary>
        public ContinuousAxisManager<double> Create() {
            var axis = Link();
            _owned.Add(axis);
            return axis;
        }

        /// <summary>
        /// An axis that starts from the zoom of the tiles but does not move them while it is zoomed, as the tiles are
        /// hidden then; <see cref="Adopt"/> hands its zoom to them. The caller disposes the axis and the subscription.
        /// </summary>
        public (ContinuousAxisManager<double> Axis, IDisposable Subscription) CreateFollower() {
            var axis = CreateHorizontalAxis(_massRange);
            if (_zoom is not null) {
                axis.Focus(_zoom);
            }
            AxisRange? laidOutRange = null;
            EventHandler handler = (_, _) => {
                var laidOut = laidOutRange is null || !IsSame(laidOutRange, axis.InitialRange);
                laidOutRange = axis.InitialRange;
                if (laidOut && _zoom is not null && IsSame(axis.Range, axis.InitialRange)) {
                    axis.Focus(_zoom);
                }
            };
            axis.RangeChanged += handler;
            return (axis, Disposable.Create(() => axis.RangeChanged -= handler));
        }

        /// <summary>Zooms the tiles as <paramref name="axis"/> is zoomed, or returns them to their whole range.</summary>
        public void Adopt(ContinuousAxisManager<double> axis) {
            _zoom = IsSame(axis.Range, axis.InitialRange) ? null : axis.Range;
            _linking = true;
            try {
                foreach (var tile in _axes) {
                    if (_zoom is null) {
                        if (!IsSame(tile.Range, tile.InitialRange)) {
                            tile.Reset();
                        }
                    }
                    else if (!IsSame(tile.Range, _zoom)) {
                        tile.Focus(_zoom);
                    }
                }
            }
            finally {
                _linking = false;
            }
        }

        private ContinuousAxisManager<double> Link() {
            var axis = CreateHorizontalAxis(_massRange);
            if (_zoom is not null) {
                axis.Focus(_zoom);
            }
            axis.RangeChanged += OnRangeChanged;
            _axes.Add(axis);
            return axis;
        }

        private void Unlink(ContinuousAxisManager<double> axis) {
            axis.RangeChanged -= OnRangeChanged;
            _axes.Remove(axis);
            _laidOutRanges.Remove(axis);
        }

        private void OnRangeChanged(object sender, EventArgs e) {
            if (_linking || sender is not ContinuousAxisManager<double> source) {
                return;
            }
            // Laying out a chart recalculates the whole range of its axis for its width before resetting it.
            var laidOut = !_laidOutRanges.TryGetValue(source, out var last) || !IsSame(last, source.InitialRange);
            _laidOutRanges[source] = source.InitialRange;
            var whole = IsSame(source.Range, source.InitialRange);
            _linking = true;
            try {
                if (whole && laidOut) {
                    if (_zoom is not null) {
                        source.Focus(_zoom);
                    }
                    return;
                }
                _zoom = whole ? null : source.Range;
                foreach (var axis in _axes) {
                    if (ReferenceEquals(axis, source)) {
                        continue;
                    }
                    if (_zoom is null) {
                        if (!IsSame(axis.Range, axis.InitialRange)) {
                            axis.Reset();
                        }
                    }
                    else if (!IsSame(axis.Range, _zoom)) {
                        axis.Focus(_zoom);
                    }
                }
            }
            finally {
                _linking = false;
            }
        }

        private static bool IsSame(AxisRange a, AxisRange b) {
            var tolerance = Math.Max(Math.Abs(b.Delta), 1d) * 1e-9;
            return Math.Abs(a.Minimum.Value - b.Minimum.Value) <= tolerance && Math.Abs(a.Maximum.Value - b.Maximum.Value) <= tolerance;
        }

        public void Dispose() {
            foreach (var axis in _axes.ToList()) {
                Unlink(axis);
            }
            foreach (var axis in _owned) {
                axis.Dispose();
            }
            _owned.Clear();
        }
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
            HandBackZoom();
            _enlargedAxes.Disposable = null;
            _enlargedMassAxis = null;
            return null;
        }
        // The spectrum enlarged before hands its zoom to the tiles, and so to this one.
        HandBackZoom();
        var disposables = new CompositeDisposable();
        // Its own m/z axis, as margins are in pixels and the chart is much wider than a tile; it starts from the zoom of the tiles.
        ContinuousAxisManager<double> horizontalAxis;
        if (_massAxes is not null) {
            var (axis, subscription) = _massAxes.CreateFollower();
            disposables.Add(subscription);
            horizontalAxis = axis;
        }
        else {
            horizontalAxis = CreateHorizontalAxis(tile.MassRange);
        }
        disposables.Add(horizontalAxis);
        var chart = CreateTile(tile.Item, tile.MassRange, horizontalAxis, tile.MirroredReference, tile.AxisType, disposables, tile.IsReference, tile.Similarity);
        _enlargedAxes.Disposable = disposables;
        _enlargedMassAxis = horizontalAxis;
        return chart;
    }

    /// <summary>Zooms the tiles as the enlarged chart was zoomed, when it is closed or moves on to another spectrum.</summary>
    private void HandBackZoom() {
        if (_enlargedMassAxis is not null && !_discardEnlargedZoom) {
            _massAxes?.Adopt(_enlargedMassAxis);
        }
        _discardEnlargedZoom = false;
    }

    private Ms2SpectrumListTileViewModel CreateTile(Ms2SpectrumListItem item, (double Minimum, double Maximum) massRange, ContinuousAxisManager<double> horizontalAxis, MsSpectrum? mirroredReference, Ms2SpectrumAxisType axisType, CompositeDisposable disposables, bool isReference = false, Ms2SpectrumSimilarity? similarity = null) {
        // Like the main MS/MS view, each spectrum gets its own vertical axis over its own intensities.
        var verticalAxis = CreateVerticalAxis(axisType, item.Spectrum);
        disposables.Add((IDisposable)verticalAxis);
        // The mirrored reference gets an axis of its own in each tile too: a chart resets its axes as it is laid out,
        // and an axis shared by every tile would redraw them all at each reset, so that a long list took seconds.
        var referenceAxis = CreateVerticalAxis(axisType, mirroredReference);
        disposables.Add((IDisposable)referenceAxis);
        return new Ms2SpectrumListTileViewModel(item, massRange, horizontalAxis, verticalAxis, referenceAxis, mirroredReference, axisType, Ms2SpectrumList.GetAxisTitle(axisType), isReference, similarity, _model.SetRepresentativeFile);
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

    public Ms2SpectrumListTileViewModel(Ms2SpectrumListItem item, (double Minimum, double Maximum) massRange, IAxisManager<double> horizontalAxis, IAxisManager<double> verticalAxis, IAxisManager<double> referenceVerticalAxis, MsSpectrum? mirroredReference, Ms2SpectrumAxisType axisType, string verticalTitle, bool isReference = false, Ms2SpectrumSimilarity? similarity = null, Func<int, Task>? setRepresentative = null) {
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
        Acquisition = item.Acquisition;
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
        // Only a sample's spectrum can stand for the spot, and only one with MS2 that does not already.
        CanSetRepresentative = setRepresentative is not null && item.FileId is not null && !isReference;
        var fileId = item.FileId;
        SetAsRepresentativeCommand = new DelegateCommand(
            () => { if (setRepresentative is not null && fileId is int id) { setRepresentative(id); } },
            () => CanSetRepresentative && HasSpectrum && !IsRepresentative);
    }

    internal Ms2SpectrumListItem Item { get; }

    /// <summary>True where this spectrum's sample can be offered as the spot's representative.</summary>
    public bool CanSetRepresentative { get; }

    /// <summary>Makes this spectrum's sample the representative of the spot.</summary>
    public ICommand SetAsRepresentativeCommand { get; }
    internal (double Minimum, double Maximum) MassRange { get; }
    /// <summary>The reference drawn under the spectrum; null when it is not shown.</summary>
    internal MsSpectrum? MirroredReference { get; }

    public string Title { get; }
    public string Detail { get; }
    /// <summary>"CE 35 eV" or "CE n/a", shown as a badge next to the title; null where there is no MS2.</summary>
    public string? CollisionEnergy { get; }
    /// <summary>How the sample's file was acquired (DDA, SWATH or AIF); null when not known.</summary>
    public string? Acquisition { get; }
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
/// <summary>One row of the list: the heading of a group, or as many of its tiles as a row holds.</summary>
internal sealed class Ms2SpectrumListRowViewModel
{
    public Ms2SpectrumListRowViewModel(Ms2SpectrumListGroupViewModel group, IReadOnlyList<Ms2SpectrumListTileViewModel> tiles, bool isHeading, bool isLast) {
        Group = group;
        Tiles = tiles;
        IsHeading = isHeading;
        IsLast = isLast;
    }

    public Ms2SpectrumListGroupViewModel Group { get; }
    public IReadOnlyList<Ms2SpectrumListTileViewModel> Tiles { get; }
    /// <summary>Whether the row is the heading band of its group.</summary>
    public bool IsHeading { get; }
    /// <summary>Whether the row closes its group, so the frame of the group ends under it.</summary>
    public bool IsLast { get; }
    /// <summary>Whether the group is framed under a heading, as when the list is grouped by class.</summary>
    public bool IsFramed => Group.HasHeading;
}

internal sealed class Ms2SpectrumListGroupViewModel
{
    public const string ReferenceGroupName = "Reference";

    public Ms2SpectrumListGroupViewModel(string? name, IReadOnlyList<Ms2SpectrumListTileViewModel> tiles) {
        Name = name;
        Tiles = tiles;
        Heading = name is null ? string.Empty : name == ReferenceGroupName ? name : $"{name} ({tiles.Count})";
        CountText = name is null || name == ReferenceGroupName ? null : tiles.Count == 1 ? "1 sample" : $"{tiles.Count} samples";
    }

    /// <summary>The class of the group; null when the list is not grouped.</summary>
    public string? Name { get; }
    /// <summary>The heading drawn over the group, such as "QC (4)"; empty when the list is not grouped.</summary>
    public string Heading { get; }
    public bool HasHeading => Name is not null;
    /// <summary>How many samples the class has, drawn beside its name, such as "4 samples"; null for the reference and when the list is not grouped.</summary>
    public string? CountText { get; }
    public IReadOnlyList<Ms2SpectrumListTileViewModel> Tiles { get; }
}
