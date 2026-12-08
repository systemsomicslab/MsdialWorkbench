using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Search;
using CompMs.App.Msdial.ViewModel.Search;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;

internal static class Program {
    [STAThread]
    private static void Main(string[] args) {
        if (args.Length == 4 && (args[0] == "--gui" || args[0] == "--check-selection-retention" || args[0] == "--probe-table")) {
            GuiBenchmark.Run(args[1], args[2], args[3], checkSelectionRetention: args[0] == "--check-selection-retention", probeTable: args[0] == "--probe-table");
            return;
        }
        if (args.Length != 1) throw new ArgumentException("Pass an alignment .arf2 file.");
        new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        var data = AlignmentResultContainer.Load(new AlignmentFileBean { FilePath = args[0] });
        var spots = new ObservableCollection<AlignmentSpotPropertyModel>(data.AlignmentSpotProperties.Select(s => new AlignmentSpotPropertyModel(s)));
        var evaluator = new MsScanMatchResultEvaluator(new MsRefSearchParameterBase())
            .Contramap<AlignmentSpotPropertyModel, MsScanMatchResult>(s => s.ScanMatchResult, (e, s) => s.IsRefMatched(e), (e, s) => s.IsSuggested(e));
        var filtering = new PeakSpotFiltering<AlignmentSpotPropertyModel>(FilterEnableStatus.All & ~FilterEnableStatus.Dt);
        var filter = new PeakFilterModel(DisplayFilter.All);
        // The two navigator types are internal; reflection lets this harness run against an existing build.
        var assembly = typeof(PeakFilterModel).Assembly;
        var managerType = assembly.GetType("CompMs.App.Msdial.Model.Search.FilterRegistrationManager`1", true).MakeGenericType(typeof(AlignmentSpotPropertyModel));
        var manager = Activator.CreateInstance(managerType, spots, filtering);
        managerType.GetMethod("AttachFilter").Invoke(manager, new object[] { spots, filter, evaluator, FilterEnableStatus.All & ~FilterEnableStatus.Dt });
        var model = managerType.GetProperty("PeakSpotNavigatorModel").GetValue(manager);
        var navigatorType = assembly.GetType("CompMs.App.Msdial.ViewModel.Search.PeakSpotNavigatorViewModel", true);
        var navigator = Activator.CreateInstance(navigatorType, model);
        var view = (System.ComponentModel.ICollectionView)navigatorType.GetProperty("PeakSpotsView").GetValue(navigator);
        var filterViewModel = (PeakFilterViewModel)navigatorType.GetProperty("PeakFilterViewModel").GetValue(navigator);
        Console.WriteLine("Spots: " + spots.Count);
        for (int i = 0; i < 8; i++) {
            var watch = Stopwatch.StartNew();
            filterViewModel.RefMatched = true;
            Pump();
            watch.Stop();
            int matched = view.Cast<object>().Count();
            Console.WriteLine("ref.matched on: {0:F3} ms, visible {1}", watch.Elapsed.TotalMilliseconds, matched);
            watch.Restart();
            filterViewModel.RefMatched = false;
            Pump();
            watch.Stop();
            Console.WriteLine("ref.matched off: {0:F3} ms, visible {1}", watch.Elapsed.TotalMilliseconds, view.Cast<object>().Count());
        }
        var selection = Stopwatch.StartNew();
        for (int i = 0; i < 1000; i++) view.MoveCurrentToPosition(i % spots.Count);
        selection.Stop();
        Console.WriteLine("collection selection: {0:F3} ms / 1000", selection.Elapsed.TotalMilliseconds);
        var dcl = System.IO.Path.ChangeExtension(args[0], ".dcl");
        if (System.IO.File.Exists(dcl)) {
            using (var loader = new CompMs.MsdialCore.MSDec.MSDecLoader(dcl, new System.Collections.Generic.List<string>())) {
                var first = Stopwatch.StartNew();
                loader.LoadMSDecResult(spots[0].MasterAlignmentID);
                first.Stop();
                var reads = Stopwatch.StartNew();
                for (int i = 0; i < 1000; i++) loader.LoadMSDecResult(spots[i % spots.Count].MasterAlignmentID);
                reads.Stop();
                Console.WriteLine("MSDec first read: {0:F3} ms; 1000 warm reads: {1:F3} ms", first.Elapsed.TotalMilliseconds, reads.Elapsed.TotalMilliseconds);
            }
        }
        GC.KeepAlive(navigator);
    }

    internal static void Pump() {
        var frame = new System.Windows.Threading.DispatcherFrame();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,
            new Action(() => frame.Continue = false));
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }
}
