using CompMs.App.Msdial.ViewModel.Chart;
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace CompMs.App.Msdial.View.Chart
{
    /// <summary>
    /// The width, or with "Height" as the parameter the height, of a tile of the MS2 spectrum list,
    /// from the width of the list and, optionally, whether the tile is mirrored.
    /// </summary>
    internal sealed class Ms2SpectrumTileSizeConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture) {
            if (values.Length < 1 || values[0] is not double width) {
                return DependencyProperty.UnsetValue;
            }
            // Room is kept for the vertical scroll bar whether it is shown or not, so the tiles do not resize
            // back and forth as the scroll bar comes and goes.
            var available = width - SystemParameters.VerticalScrollBarWidth - 2 * Ms2SpectrumListViewModel.TileSpacing;
            var mirrored = values.Length > 1 && values[1] is true;
            var size = Ms2SpectrumListViewModel.GetTileSize(available, mirrored);
            return string.Equals(parameter as string, "Height", StringComparison.Ordinal) ? size.Height : size.Width;
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) {
            throw new NotSupportedException();
        }
    }
}
