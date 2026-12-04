using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Loader;
using CompMs.App.Msdial.Model.Setting;
using CompMs.Graphics.Base;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.Linq;
using System.Reactive.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CompMs.App.Msdial.View.Chart;

// A virtualized table cell draws all its bars in one visual and connects to the row only while loaded.
public sealed class PeakTableBarChart : FrameworkElement
{
    public static readonly DependencyProperty BarItemsLoaderProperty = DependencyProperty.Register(
        nameof(BarItemsLoader), typeof(IObservable<IBarItemsLoader>), typeof(PeakTableBarChart),
        new PropertyMetadata(null, (d, _) => ((PeakTableBarChart)d).ConnectBars()));

    public static readonly DependencyProperty FileClassesProperty = DependencyProperty.Register(
        nameof(FileClasses), typeof(FileClassPropertiesModel), typeof(PeakTableBarChart),
        new PropertyMetadata(null, (d, _) => ((PeakTableBarChart)d).ConnectClassOrder()));

    public static readonly DependencyProperty ClassBrushProperty = DependencyProperty.Register(
        nameof(ClassBrush), typeof(IBrushMapper<BarItem>), typeof(PeakTableBarChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IObservable<IBarItemsLoader>? BarItemsLoader {
        get => (IObservable<IBarItemsLoader>?)GetValue(BarItemsLoaderProperty);
        set => SetValue(BarItemsLoaderProperty, value);
    }

    public FileClassPropertiesModel? FileClasses {
        get => (FileClassPropertiesModel?)GetValue(FileClassesProperty);
        set => SetValue(FileClassesProperty, value);
    }

    public IBrushMapper<BarItem>? ClassBrush {
        get => (IBrushMapper<BarItem>?)GetValue(ClassBrushProperty);
        set => SetValue(ClassBrushProperty, value);
    }

    private const double CategoryMargin = 0.05;
    private const double BarWidth = 0.95;
    private static readonly Pen Outline = CreateOutline();

    private SpotBarItemCollection? _items;
    private IDisposable? _loadingSubscription;
    private IDisposable? _orderSubscription;
    private IReadOnlyList<string>? _classOrder;
    private readonly List<(BarItem Item, Rect Bounds)> _bars = new();
    private bool _loading;
    private BarItem? _hoveredBar;
    private DispatcherTimer? _toolTipTimer;

    public PeakTableBarChart() {
        Loaded += (_, _) => {
            ConnectClassOrder();
            ConnectBars();
        };
        Unloaded += (_, _) => {
            ReleaseBars();
            _orderSubscription?.Dispose();
            _orderSubscription = null;
            _classOrder = null;
        };
        DataContextChanged += (_, _) => ConnectBars();
    }

    private void ConnectBars() {
        if (!IsLoaded) {
            return;
        }
        ReleaseBars();
        if (DataContext is AlignmentSpotPropertyModel spot && BarItemsLoader is { } loader) {
            _items = SpotBarItemCollection.Create(spot, loader);
            ((INotifyCollectionChanged)_items).CollectionChanged += OnBarsChanged;
            _loadingSubscription = _items.IsLoading.ObserveOnDispatcher().Subscribe(SetLoading);
        }
    }

    private void ReleaseBars() {
        _loadingSubscription?.Dispose();
        _loadingSubscription = null;
        if (_items is { } items) {
            ((INotifyCollectionChanged)items).CollectionChanged -= OnBarsChanged;
            items.Dispose();
            _items = null;
        }
        _bars.Clear();
        SetHoveredBar(null);
        SetLoading(false);
        InvalidateVisual();
    }

    private void ConnectClassOrder() {
        if (!IsLoaded) {
            return;
        }
        _orderSubscription?.Dispose();
        _classOrder = null;
        _orderSubscription = FileClasses?.OrderedClasses.ObserveOnDispatcher().Subscribe(order => {
            _classOrder = order;
            InvalidateVisual();
        });
        InvalidateVisual();
    }

    private void OnBarsChanged(object? sender, NotifyCollectionChangedEventArgs e) => InvalidateVisual();

    private void SetLoading(bool loading) {
        if (_loading != loading) {
            _loading = loading;
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    protected override Size MeasureOverride(Size availableSize) {
        if (_loading) {
            var label = CreateLoadingLabel();
            return new Size(label.Width + 1, label.Height + 1);
        }
        return new Size(1, 1);
    }

    protected override void OnRender(DrawingContext drawingContext) {
        drawingContext.DrawRectangle(Brushes.WhiteSmoke, null, new Rect(RenderSize));
        _bars.Clear();
        const double left = 1d;
        var width = ActualWidth - left;
        var height = ActualHeight - 1d;
        if (width <= 0 || height <= 0) {
            return;
        }

        drawingContext.PushClip(new RectangleGeometry(new Rect(left, 0d, width, height)));
        DrawBars(drawingContext, left, width, height);
        if (_loading) {
            var label = CreateLoadingLabel();
            label.MaxTextWidth = width;
            label.TextAlignment = TextBlock.GetTextAlignment(this);
            drawingContext.DrawText(label, new Point(left, 0d));
        }
        drawingContext.Pop();
        if (_hoveredBar is not null) {
            UpdateHoveredBar(Mouse.GetPosition(this));
        }
    }

    private void DrawBars(DrawingContext drawingContext, double left, double width, double height) {
        if (_items is not { Count: > 0 } items) {
            return;
        }

        // The loader produces one bar per class. The detail chart uses the same five percent category margin.
        var byClass = items.ToDictionary(item => item.Class);
        var order = _classOrder is null ? items.Select(item => item.Class) : _classOrder.Where(byClass.ContainsKey);
        var visible = order.Select(cls => byClass[cls]).ToArray();
        if (visible.Length == 0) {
            return;
        }

        var pitch = width / (visible.Length * (1 + 2 * CategoryMargin));
        var start = left + pitch * visible.Length * CategoryMargin;
        var barWidth = (visible.Length == 1 ? width : pitch) * BarWidth;
        var min = 0d;
        var max = items.Max(item => item.Height);
        if (double.IsNaN(max) || max < 0d) {
            max = 0d;
        }
        if (max <= 1e-10) {
            min -= 1d;
            max += 1d;
        }
        var baseline = height * max / (max - min);
        var mapper = ClassBrush;
        for (var i = 0; i < visible.Length; i++) {
            var item = visible[i];
            var top = height * ((max - item.Height) / (max - min));
            if (double.IsNaN(top) || double.IsInfinity(top)) {
                continue;
            }
            var center = start + pitch * (i + 0.5);
            var bar = new Rect(center - barWidth / 2, Math.Min(top, baseline), barWidth, Math.Abs(top - baseline));
            drawingContext.DrawRectangle(mapper?.Map(item) ?? Brushes.Blue, Outline, bar);
            bar.Inflate(Outline.Thickness / 2, Outline.Thickness / 2);
            bar.Intersect(new Rect(left, 0d, width, height));
            _bars.Add((item, bar));
        }
    }

    private FormattedText CreateLoadingLabel() => new(
        "Loading", Language.GetSpecificCulture(), FlowDirection,
        new Typeface(TextElement.GetFontFamily(this), TextElement.GetFontStyle(this),
            TextElement.GetFontWeight(this), TextElement.GetFontStretch(this)),
        TextElement.GetFontSize(this), TextElement.GetForeground(this), VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        UpdateHoveredBar(e.GetPosition(this));
    }

    protected override void OnMouseLeave(MouseEventArgs e) {
        base.OnMouseLeave(e);
        SetHoveredBar(null);
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e) {
        base.OnPreviewMouseDown(e);
        SetHoveredBar(null);
    }

    internal void UpdateHoveredBar(Point point) => SetHoveredBar(GetBarAt(point));

    internal BarItem? GetBarAt(Point point) {
        foreach (var (item, bounds) in _bars) {
            if (bounds.Contains(point)) {
                return item;
            }
        }
        return null;
    }

    private void SetHoveredBar(BarItem? item) {
        if (ReferenceEquals(_hoveredBar, item)) {
            return;
        }
        _hoveredBar = item;
        if (item is null) {
            _toolTipTimer?.Stop();
            if (ToolTip is ToolTip toolTipToClose) {
                toolTipToClose.IsOpen = false;
            }
            return;
        }

        // WPF sees the whole chart as one input element, so start the delay when a bar is hit.
        if (ToolTip is not ToolTip toolTip) {
            ToolTipService.SetIsEnabled(this, false);
            toolTip = new ToolTip {
                PlacementTarget = this,
                Placement = PlacementMode.Mouse,
                IsHitTestVisible = false,
            };
            ToolTip = toolTip;
        }
        toolTip.Content = string.Format(Language.GetSpecificCulture(), "Class: {0}    Height: {1}", item.Class, item.Height);
        if (!toolTip.IsOpen) {
            if (_toolTipTimer is null) {
                _toolTipTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher);
                _toolTipTimer.Tick += OnToolTipTimerTick;
            }
            _toolTipTimer.Stop();
            _toolTipTimer.Interval = TimeSpan.FromMilliseconds(ToolTipService.GetInitialShowDelay(this));
            _toolTipTimer.Start();
        }
    }

    private void OnToolTipTimerTick(object? sender, EventArgs e) {
        var timer = (DispatcherTimer)sender!;
        timer.Stop();
        if (ToolTip is ToolTip toolTip && _hoveredBar is not null) {
            toolTip.IsOpen = !toolTip.IsOpen;
            if (toolTip.IsOpen) {
                timer.Interval = TimeSpan.FromMilliseconds(ToolTipService.GetShowDuration(this));
                timer.Start();
            }
        }
    }

    private static Pen CreateOutline() {
        var pen = new Pen(Brushes.Black, 1);
        pen.Freeze();
        return pen;
    }
}
