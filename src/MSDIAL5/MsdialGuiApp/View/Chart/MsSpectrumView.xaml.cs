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

namespace CompMs.App.Msdial.View.Chart
{
    /// <summary>
    /// Interaction logic for MsSpectrumView.xaml
    /// </summary>
    public partial class MsSpectrumView : UserControl
    {
        public MsSpectrumView() {
            InitializeComponent();
        }

        public static readonly DependencyProperty AcquisitionProperty =
            DependencyProperty.Register(nameof(Acquisition), typeof(string), typeof(MsSpectrumView), new PropertyMetadata(null));

        /// <summary>How the measured file was acquired (DDA, SWATH or AIF), labeled beside "Measurement"; no label when null.</summary>
        public string? Acquisition {
            get => (string?)GetValue(AcquisitionProperty);
            set => SetValue(AcquisitionProperty, value);
        }
    }
}
