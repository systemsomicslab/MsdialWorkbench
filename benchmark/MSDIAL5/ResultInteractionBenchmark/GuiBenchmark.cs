using System;
using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Search;
using CompMs.App.Msdial.View.Chart;
using CompMs.App.Msdial.View.Information;
using CompMs.App.Msdial.View.Lcms;
using CompMs.App.Msdial.View.Search;
using CompMs.Graphics.Behavior;
using CompMs.Graphics.Chart;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parser;
using CompMs.MsdialLcMsApi.DataObj;
using Reactive.Bindings;
using Reactive.Bindings.Notifiers;

internal static class GuiBenchmark {
    private const string Namespace = "CompMs.App.Msdial.";
    private static readonly Assembly AppAssembly = typeof(PeakFilterModel).Assembly;
    private static readonly Size SurfaceSize = new Size(1250, 850);

    public static void Run(string alignmentPath, string datasetPath, string filterName, bool checkSelectionRetention, bool probeTable) {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources["MainThemeColor"] = Brushes.LightBlue;
        app.Resources["SubThemeColor"] = Brushes.DarkGreen;
        app.Resources["AccentColor"] = Brushes.DeepPink;
        app.Resources.MergedDictionaries.Add(new ResourceDictionary {
            Source = new Uri("pack://application:,,,/MSDIAL;component/Icons.xaml"),
        });
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());

        var directory = Path.GetDirectoryName(datasetPath);
        using var streams = new DirectoryTreeStreamManager(directory);
        var storage = MsdialLcmsDataStorage.Serializer.LoadAsync(streams, Path.GetFileName(datasetPath), directory, "").GetAwaiter().GetResult();
        storage.FixDatasetFolder(directory);
        var stem = Path.GetFileNameWithoutExtension(alignmentPath);
        var alignment = storage.AlignmentFiles.SingleOrDefault(f => string.Equals(Path.GetFileNameWithoutExtension(f.FilePath), stem, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException("Alignment file is not in the dataset. Available: " + string.Join(", ", storage.AlignmentFiles.Select(f => f.FilePath)));
        // The saved logical .arf path is used to locate the per-sample and drift sidecars.
        // MS-DIAL's reader resolves that logical path to the physical .arf2 container.
        alignment.FilePath = Path.Combine(Path.GetDirectoryName(alignmentPath), Path.GetFileName(alignment.FilePath));
        using var files = new AnalysisFileBeanModelCollection(storage.AnalysisFiles);
        using var alignmentFile = new AlignmentFileBeanModel(alignment, storage.AnalysisFiles);
        var evaluator = FacadeMatchResultEvaluator.FromDataBases(storage.DataBases);
        var filters = new PeakSpotFiltering<AlignmentSpotPropertyModel>(FilterEnableStatus.All & ~FilterEnableStatus.Dt);
        var filterModel = new PeakFilterModel(DisplayFilter.All & ~DisplayFilter.CcsMatched);
        using var broker = new MessageBroker();
        // MS-FINDER is only used by its own command. Its factory deletes project temporary files on disposal.
        using var model = (IDisposable)Create("Model.Lcms.LcmsAlignmentModel", alignmentFile, evaluator, storage.DataBases, filters,
            filterModel, storage.DataBaseMapper, storage.Parameter,
            new FilePropertiesModel(storage.Parameter.ProjectParam), storage.AnalysisFiles, files, null, broker);
        ((AlignmentResultContainer)Get(model, "Container")).LoadAlginedPeakPropertiesTask.GetAwaiter().GetResult();
        var target = (ReactivePropertySlim<AlignmentSpotPropertyModel>)Get(model, "Target");
        var spots = ((IEnumerable)Get(model, "Ms1Spots")).Cast<AlignmentSpotPropertyModel>().ToArray();
        if (spots.Length < 2) throw new InvalidOperationException("At least two spots are required.");
        var similarity = Get(model, "SpectraSimilarityMapModel");
        if (checkSelectionRetention) {
            MeasureSimilarityRetention(similarity, target, spots, verify: true);
            return;
        }
        using var focus = (IDisposable)Create("ViewModel.Service.FocusControlManager");
        using var vm = (IDisposable)Create("ViewModel.Lcms.LcmsAlignmentViewModel", model, broker, focus);
        var navigatorVm = Get(vm, "PeakSpotNavigatorViewModel");
        var view = (ICollectionView)Get(navigatorVm, "PeakSpotsView");
        Console.WriteLine($"Alignment GUI: {spots.Length} spots, {files.AnalysisFiles.Count()} files, filter {filterName}");

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
        root.ColumnDefinitions.Add(new ColumnDefinition());
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(380) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(410) });
        root.RowDefinitions.Add(new RowDefinition());
        var navigator = new PeakSpotNavigatorView { DataContext = navigatorVm };
        Add(root, navigator, 0, 0);
        var filter = filterName == "RefMatched" ? DisplayFilter.RefMatched : DisplayFilter.Ms2Acquired;
        var checkboxName = filter == DisplayFilter.RefMatched ? "CheckBox_PlotIdentifiedOnly" : "CheckBox_PlotMsMsOnly";
        var checkbox = (CheckBox)navigator.FindName(checkboxName);
        var expectedFilteredCount = filter == DisplayFilter.RefMatched
            ? spots.Count(spot => spot.IsRefMatched(evaluator))
            : spots.Count(spot => spot.IsMsmsAssigned);

        using var host = new HwndSource(new HwndSourceParameters("MS-DIAL benchmark") {
            Width = (int)SurfaceSize.Width,
            Height = (int)SurfaceSize.Height,
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP without WS_VISIBLE.
        });
        host.RootVisual = root;
        var render = new RenderTargetBitmap((int)SurfaceSize.Width, (int)SurfaceSize.Height, 96, 96, PixelFormats.Pbgra32);
        if (!probeTable) {
            RunScenario("navigator");
        }
        var plot = new AlignmentPeakPlotView { DataContext = Get(vm, "PlotViewModel") };
        Add(root, plot, 1, 0);
        if (!probeTable) {
            RunScenario("navigator + plot");
            var scatter = (ScatterControlSlim)plot.FindName("alignmentScatter");
            if (scatter.SelectedItem != target.Value || !scatter.SelectedPoint.HasValue) {
                throw new InvalidOperationException("The plot did not receive the selection.");
            }
        }

        var eic = new AlignmentEicView { DataContext = Get(vm, "AlignmentEicViewModel") };
        var spectra = new AlignmentMs2SpectrumView { DataContext = Get(vm, "Ms2SpectrumViewModel") };
        var information = new PeakInformationView { DataContext = Get(vm, "PeakInformationViewModel") };
        Add(root, eic, 1, 1);
        Add(root, spectra, 2, 0);
        Add(root, information, 2, 1);
        if (!probeTable) {
            RunScenario("navigator + plot + EIC + MS2 + peak panel");
        }

        var table = new LcmsAlignmentSpotTableView { DataContext = Get(vm, "AlignmentSpotTableViewModel") };
        Add(root, table, 0, 1);
        Grid.SetColumnSpan(table, 2);
        eic.Visibility = Visibility.Collapsed;
        var grid = (DataGrid)table.FindName("PeakSpotView");
        RunScenario("navigator + plot + MS2 + peak panel + spot table", grid);
        Console.WriteLine($"  Grid realized rows: {CountRows(grid)}, row virtualization: {grid.EnableRowVirtualization}");
        if (probeTable) {
            DataGridScrollToSelectionBehavior.SetEnable(grid, false);
            RunScenario("same spot table without scroll to selection", grid);
            DataGridScrollToSelectionBehavior.SetEnable(grid, true);
        }
        var barChartColumn = grid.Columns.Single(column => Equals(column.Header, "BarChart"));
        if (probeTable) {
            ProbeBarChartLifetime(root, render, grid, barChartColumn);
        }
        else {
            grid.Columns.Remove(barChartColumn);
        }
        RunScenario("same spot table without BarChart column", grid);
        root.Children.Clear();
        // Let selection work started by the final measurement finish before disposing the model.
        Settle();
        MeasureSimilarityRetention(similarity, target, spots);

        void RunScenario(string name, DataGrid table = null) {
            Draw(root, render);
            Console.WriteLine(name);
            using var activity = table is null ? null : new TableActivity(table, view);
            for (var i = 0; i < 7; i++) {
                var index = (i + 1) * (spots.Length - 1) / 8;
                var spot = spots[index];
                Measure("select", () => {
                    if (ReferenceEquals(spot, target.Value)) {
                        spot = spots[(index + 1) % spots.Length];
                    }
                    if (table is null) target.Value = spot;
                    else table.SetCurrentValue(DataGrid.SelectedItemProperty, spot);
                }, root, render, activity);
                if (target.Value != spot) throw new InvalidOperationException("The selected spot did not reach the model.");
                Measure("filter on", () => checkbox.SetCurrentValue(CheckBox.IsCheckedProperty, true), root, render, activity);
                VerifyFilter(enabled: true, expectedCount: expectedFilteredCount);
                Measure("filter off", () => checkbox.SetCurrentValue(CheckBox.IsCheckedProperty, false), root, render, activity);
                VerifyFilter(enabled: false, expectedCount: spots.Length);
                if (i == 0) Console.WriteLine("  Filtered spots: " + expectedFilteredCount);
            }
        }

        void VerifyFilter(bool enabled, int expectedCount) {
            var applied = (filterModel.CheckedFilter & filter) != 0;
            var visible = view.Cast<object>().Count();
            if (applied != enabled || visible != expectedCount) {
                throw new InvalidOperationException($"Expected {filterName} enabled={enabled} with {expectedCount} visible spots, got enabled={applied} with {visible}.");
            }
        }
    }

    private static int CountRows(DependencyObject element) {
        if (element is DataGridRow) return 1;
        return Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(element))
            .Sum(i => CountRows(VisualTreeHelper.GetChild(element, i)));
    }

    private static void ProbeBarChartLifetime(Grid root, RenderTargetBitmap render, DataGrid grid, DataGridColumn column) {
        var subscription = typeof(SpotBarItemCollection).GetField("_unsubscriber", BindingFlags.Instance | BindingFlags.NonPublic);
        var removedCollections = new System.Collections.Generic.List<SpotBarItemCollection>();
        foreach (var chart in FindVisuals<SmallClassBarChart>(grid)) {
            if (FindVisuals<BarControl>(chart).SingleOrDefault()?.ItemsSource is SpotBarItemCollection items) {
                chart.Unloaded += (_, _) => removedCollections.Add(items);
            }
        }
        // Keep the probe runnable with the older app binary for before/after comparisons.
        var tableChart = AppAssembly.GetType("CompMs.App.Msdial.View.Chart.PeakTableBarChart");
        var tableItems = tableChart?.GetField("_items", BindingFlags.Instance | BindingFlags.NonPublic);
        if (tableItems is not null) {
            foreach (var chart in FindVisuals<FrameworkElement>(grid).Where(tableChart.IsInstanceOfType)) {
                if (tableItems.GetValue(chart) is SpotBarItemCollection items) {
                    chart.Unloaded += (_, _) => removedCollections.Add(items);
                }
            }
        }
        grid.Columns.Remove(column);
        Draw(root, render);
        Settle();
        var active = removedCollections.Count(items => subscription.GetValue(items) is not null);
        Console.WriteLine($"  Bar charts unloaded: {removedCollections.Count}; collections still subscribed: {active}");
    }

    private static System.Collections.Generic.IEnumerable<T> FindVisuals<T>(DependencyObject element) where T : DependencyObject {
        if (element is T match) {
            yield return match;
        }
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++) {
            foreach (var descendant in FindVisuals<T>(VisualTreeHelper.GetChild(element, i))) {
                yield return descendant;
            }
        }
    }

    private static void MeasureSimilarityRetention(object similarity, ReactivePropertySlim<AlignmentSpotPropertyModel> target,
        AlignmentSpotPropertyModel[] spots, bool verify = false) {
        var iterations = Math.Min(10, spots.Length - 1);
        // Count the lifetime collection of the similarity map, which is never shown in the harness.
        var collection = typeof(CompMs.CommonMVVM.DisposableModelBase)
            .GetProperty("Disposables", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(similarity);
        var disposables = (IEnumerable)collection;
        Settle();
        var start = ReferenceEquals(target.Value, spots[0]) ? spots.Length - 1 : 0;
        SelectAndWait(spots[start]);
        var before = disposables.Cast<object>().Count();
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < iterations; i++) {
            var offset = (i + 1) * (spots.Length - 1) / iterations;
            SelectAndWait(spots[(start + offset) % spots.Length]);
        }
        var after = disposables.Cast<object>().Count();
        Console.WriteLine($"Similarity map never opened: lifetime disposables {before} -> {after} after {iterations} selections ({watch.Elapsed.TotalSeconds:F2} s including waits)");
        if (verify && after != before) {
            throw new InvalidOperationException($"Selection retained {after - before} extra lifetime objects. Expected 0.");
        }

        void SelectAndWait(AlignmentSpotPropertyModel spot) {
            var previous = Get(similarity, "OrderedFiles");
            target.Value = spot;
            var timeout = Stopwatch.StartNew();
            do {
                Settle();
                if (timeout.Elapsed > TimeSpan.FromSeconds(5)) {
                    throw new TimeoutException($"Similarity calculation did not publish for spot {spot.MasterAlignmentID}. "
                        + $"Selected: {target.Value?.MasterAlignmentID}, lifetime entries: {disposables.Cast<object>().Count()}.");
                }
            } while (ReferenceEquals(previous, Get(similarity, "OrderedFiles")));
        }
    }

    private static void Measure(string operation, Action change, Grid root, RenderTargetBitmap render, TableActivity activity) {
        Settle();
        activity?.Reset();
        var watch = Stopwatch.StartNew();
        change();
        Program.Pump();
        root.UpdateLayout();
        var dispatcher = watch.Elapsed.TotalMilliseconds;
        Draw(root, render);
        Console.WriteLine($"  {operation}: dispatcher + layout {dispatcher:F2} ms, including bitmap {watch.Elapsed.TotalMilliseconds:F2} ms");
        activity?.Report();
    }

    private sealed class TableActivity : IDisposable {
        private readonly DataGrid _table;
        private readonly ICollectionView _view;
        private int _rowsLoaded, _rowsUnloaded, _viewResets;

        public TableActivity(DataGrid table, ICollectionView view) {
            _table = table;
            _view = view;
            _table.LoadingRow += OnLoadingRow;
            _table.UnloadingRow += OnUnloadingRow;
            _view.CollectionChanged += OnCollectionChanged;
        }

        public void Reset() => (_rowsLoaded, _rowsUnloaded, _viewResets) = (0, 0, 0);

        public void Report() =>
            Console.WriteLine($"    Table activity: {_rowsLoaded} row loads, {_rowsUnloaded} row unloads, {_viewResets} view resets");

        private void OnLoadingRow(object sender, DataGridRowEventArgs e) => _rowsLoaded++;
        private void OnUnloadingRow(object sender, DataGridRowEventArgs e) => _rowsUnloaded++;

        private void OnCollectionChanged(object sender, NotifyCollectionChangedEventArgs e) {
            if (e.Action == NotifyCollectionChangedAction.Reset) {
                _viewResets++;
            }
        }

        public void Dispose() {
            _table.LoadingRow -= OnLoadingRow;
            _table.UnloadingRow -= OnUnloadingRow;
            _view.CollectionChanged -= OnCollectionChanged;
        }
    }

    private static void Settle() {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) => frame.Continue = false;
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    private static void Draw(Grid root, RenderTargetBitmap render) {
        root.Measure(SurfaceSize);
        root.Arrange(new Rect(SurfaceSize));
        root.UpdateLayout();
        render.Clear();
        render.Render(root);
    }

    private static object Create(string name, params object[] args) {
        var type = AppAssembly.GetType(Namespace + name, throwOnError: true);
        try {
            return Activator.CreateInstance(type, args);
        }
        catch (MissingMethodException ex) {
            throw new InvalidOperationException($"Could not create {name} with ({string.Join(", ", args.Select(a => a?.GetType().Name ?? "null"))}). "
                + string.Join(" / ", type.GetConstructors().Select(c => c.ToString())), ex);
        }
    }

    private static object Get(object instance, string name) =>
        instance.GetType().GetProperty(name).GetValue(instance);

    private static void Add(Grid root, FrameworkElement control, int column, int row) {
        Grid.SetColumn(control, column);
        Grid.SetRow(control, row);
        root.Children.Add(control);
    }
}
