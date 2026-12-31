using CompMs.App.Msdial.ViewModel.Chart;
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace CompMs.App.Msdial.View.Chart;

/// <summary>
/// The width, or with "Height" as the parameter the height, of a tile of the MS2 spectrum list,
/// from the width of the list and, optionally, whether the tile is mirrored and how many tiles a row holds.
/// </summary>
internal sealed class Ms2SpectrumTileSizeConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture) {
        if (values.Length < 1 || values[0] is not double width) {
            return DependencyProperty.UnsetValue;
        }
        var available = GetAvailableWidth(width);
        var mirrored = values.Length > 1 && values[1] is true;
        var columns = values.Length > 2 && values[2] is int n ? n : Ms2SpectrumListViewModel.Columns;
        var size = Ms2SpectrumListViewModel.GetTileSize(available, mirrored, columns);
        return string.Equals(parameter as string, "Height", StringComparison.Ordinal) ? size.Height : size.Width;
    }

    /// <summary>
    /// The width the tiles of a row share in a list of the given width. Room is kept for the vertical scroll bar
    /// whether it is shown or not, so the tiles do not resize back and forth as the scroll bar comes and goes.
    /// </summary>
    internal static double GetAvailableWidth(double listWidth) {
        return listWidth - SystemParameters.VerticalScrollBarWidth - 2 * Ms2SpectrumListViewModel.TileSpacing;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) {
        throw new NotSupportedException();
    }
}
