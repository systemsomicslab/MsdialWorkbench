using CompMs.App.Msdial.ViewModel.Chart;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace CompMs.App.Msdial.View.Chart
{
    /// <summary>
    /// Every MS2 spectrum of the selected peak or alignment spot, drawn as tiles.
    /// </summary>
    public partial class Ms2SpectrumListView : UserControl
    {
        public Ms2SpectrumListView() {
            InitializeComponent();
            DataContextChanged += (_, _) => PassAvailableWidth();
        }

        // The list cuts the tiles into rows as wide as the list, as many as the tile size converter fits in it.
        private void TileList_SizeChanged(object sender, SizeChangedEventArgs e) {
            PassAvailableWidth();
        }

        private void PassAvailableWidth() {
            if (DataContext is Ms2SpectrumListViewModel vm && TileList.ActualWidth > 0d) {
                vm.AvailableWidth.Value = Ms2SpectrumTileSizeConverter.GetAvailableWidth(TileList.ActualWidth);
            }
        }

        // The wheel over a chart zooms it. The zoom behavior leaves the event unhandled,
        // so without this the list around the tiles would scroll at the same time.
        private void Chart_MouseWheel(object sender, MouseWheelEventArgs e) {
            e.Handled = true;
        }
    }
}
