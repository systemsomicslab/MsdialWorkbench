using System.Windows;

namespace CompMs.App.Msdial.View.Core;

/// <summary>What the person chose for a project with unsaved changes when MS-DIAL is closed.</summary>
internal enum UnsavedProjectChoice
{
    Cancel,
    Save,
    DontSave,
}

/// <summary>Asks whether to save a project with unsaved changes before MS-DIAL closes.</summary>
public partial class UnsavedProjectDialog : Window
{
    public UnsavedProjectDialog() {
        InitializeComponent();
        Loaded += (_, _) => Button_Save.Focus();
    }

    /// <summary>The choice; Cancel when the dialog was closed any other way (Esc included).</summary>
    internal UnsavedProjectChoice Choice { get; private set; } = UnsavedProjectChoice.Cancel;

    internal static UnsavedProjectChoice Ask(Window owner) {
        var dialog = new UnsavedProjectDialog { Owner = owner };
        dialog.ShowDialog();
        return dialog.Choice;
    }

    private void Button_Save_Click(object sender, RoutedEventArgs e) {
        Choice = UnsavedProjectChoice.Save;
        DialogResult = true;
    }

    private void Button_DontSave_Click(object sender, RoutedEventArgs e) {
        Choice = UnsavedProjectChoice.DontSave;
        DialogResult = true;
    }
}
