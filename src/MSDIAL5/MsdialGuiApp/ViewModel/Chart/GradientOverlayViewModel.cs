using CompMs.CommonMVVM;
using CompMs.Graphics.AxisManager.Generic;
using CompMs.Graphics.Core.Base;
using CompMs.MsdialCore.Acquisition;
using Reactive.Bindings;
using Reactive.Bindings.Extensions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Linq;
using System.Threading.Tasks;
using System.Windows.Media;

namespace CompMs.App.Msdial.ViewModel.Chart;

/// <summary>
/// The %B of the LC gradient over the run, drawn over a chromatogram on its own 0–100 % scale.
/// </summary>
internal sealed class GradientOverlayViewModel : ViewModelBase
{
    private static readonly Pen GradientPen = CreatePen();

    public GradientOverlayViewModel(string? rawDataPath, AcquisitionConditionsReader? reader = null) {
        reader ??= AcquisitionConditionsReader.Shared;
        Points = new ReactivePropertySlim<IReadOnlyList<GradientPoint>>(Array.Empty<GradientPoint>()).AddTo(Disposables);
        HasGradient = Points.Select(p => p.Count > 0).ToReadOnlyReactivePropertySlim().AddTo(Disposables);
        IsVisible = new ReactivePropertySlim<bool>(true).AddTo(Disposables);
        if (AcquisitionConditionsReader.CanReadMethod(rawDataPath)) {
            Task.Run(() => reader.ReadLcMethod(rawDataPath!))
                .ContinueWith(t => {
                    if (t.Status == TaskStatus.RanToCompletion && t.Result is { } method && !Points.IsDisposed) {
                        Points.Value = method.Gradient.PercentB;
                    }
                }, TaskScheduler.Default);
        }
    }

    /// <summary>The corners of %B over time (minutes); empty when the file records no gradient.</summary>
    public ReactivePropertySlim<IReadOnlyList<GradientPoint>> Points { get; }
    public ReadOnlyReactivePropertySlim<bool> HasGradient { get; }
    public ReactivePropertySlim<bool> IsVisible { get; }

    /// <summary>0 at the bottom of the chart and 100 % a little below its top, so the line stays clear of the frame.</summary>
    public IAxisManager<double> VerticalAxis { get; } = new ContinuousAxisManager<double>(new AxisRange(0d, 100d), new ConstantMargin(0, 10));
    public Pen LinePen => GradientPen;

    private static Pen CreatePen() {
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(0xC0, 0x50, 0x20)), 1.5) { DashStyle = DashStyles.Dash };
        pen.Freeze();
        return pen;
    }
}
