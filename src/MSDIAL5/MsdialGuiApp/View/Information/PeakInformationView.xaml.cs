using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;

namespace CompMs.App.Msdial.View.Information
{
    /// <summary>
    /// Interaction logic for PeakInformationView.xaml
    /// </summary>
    public partial class PeakInformationView : UserControl
    {
        public static readonly DependencyProperty SelectedPeakProperty = DependencyProperty.Register(
            nameof(SelectedPeak), typeof(object), typeof(PeakInformationView),
            new PropertyMetadata(null, OnSelectedPeakChanged));

        public object? SelectedPeak {
            get => GetValue(SelectedPeakProperty);
            set => SetValue(SelectedPeakProperty, value);
        }

        public PeakInformationView() {
            InitializeComponent();
            SetBinding(SelectedPeakProperty, new Binding("SelectedPeak.Value"));
        }

        private static void OnSelectedPeakChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e) {
            ((PeakInformationView)sender).DetailsScrollViewer.ScrollToVerticalOffset(0);
        }
    }
}
