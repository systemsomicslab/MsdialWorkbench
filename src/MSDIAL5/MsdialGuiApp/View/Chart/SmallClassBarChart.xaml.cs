using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.ViewModel.Chart;
using CompMs.Graphics.Base;
using CompMs.Graphics.Design;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CompMs.App.Msdial.View.Chart
{
    /// <summary>
    /// Interaction logic for SmallClassBarChart.xaml
    /// </summary>
    public partial class SmallClassBarChart : UserControl
    {
        private Func<SmallClassBarChartViewModel>? _source;
        private SmallClassBarChartViewModel? _chart;

        public SmallClassBarChart() {
            InitializeComponent();

            Loaded += (_, _) => UpdateChart(DataContext as Func<SmallClassBarChartViewModel>);
            Unloaded += (_, _) => UpdateChart(null);
            DataContextChanged += (_, e) => {
                if (IsLoaded) {
                    UpdateChart(e.NewValue as Func<SmallClassBarChartViewModel>);
                }
            };
        }

        private void UpdateChart(Func<SmallClassBarChartViewModel>? source) {
            if (ReferenceEquals(source, _source)) {
                return;
            }
            var previous = _chart;
            _chart = source?.Invoke();
            _source = source;
            ChartContent.DataContext = _chart;
            previous?.Dispose();
        }

        public static readonly DependencyProperty ClassBrushProperty =
            DependencyProperty.Register(
                nameof(ClassBrush), typeof(IBrushMapper<BarItem>), typeof(SmallClassBarChart),
                new FrameworkPropertyMetadata(
                    new ConstantBrushMapper<BarItem>(Brushes.Blue)));

        public IBrushMapper<BarItem> ClassBrush {
            get => (IBrushMapper<BarItem>)GetValue(ClassBrushProperty); 
            set => SetValue(ClassBrushProperty, value);
        }
    }
}
