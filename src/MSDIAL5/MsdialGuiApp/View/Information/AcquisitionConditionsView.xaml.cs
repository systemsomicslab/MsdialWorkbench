using System.Windows.Controls;

namespace CompMs.App.Msdial.View.Information;

/// <summary>
/// Shows the LC or MS conditions of the selected analysis file.
/// </summary>
public partial class AcquisitionConditionsView : UserControl
{
    public AcquisitionConditionsView() {
        InitializeComponent();
    }

    // The gradient table's columns have plain names because the grid binds to them; this gives them their headers.
    private void GradientGrid_AutoGeneratingColumn(object sender, DataGridAutoGeneratingColumnEventArgs e) {
        e.Column.Header = e.PropertyName switch
        {
            "Time" => "Time (min)",
            "Flow" => "Flow (mL/min)",
            "A" => "A (%)",
            "B" => "B (%)",
            "C" => "C (%)",
            "D" => "D (%)",
            _ => e.PropertyName,
        };
    }
}
