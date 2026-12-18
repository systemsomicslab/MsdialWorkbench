using System.Windows;

namespace CompMs.App.Msdial.View.Core;

/// <summary>Says, before MS-DIAL closes, that the project saved on the way out was saved.</summary>
public partial class ProjectSavedDialog : Window
{
    public ProjectSavedDialog() {
        InitializeComponent();
        Loaded += (_, _) => Button_Ok.Focus();
    }

    internal static void Show(Window owner) {
        new ProjectSavedDialog { Owner = owner }.ShowDialog();
    }

    private void Button_Ok_Click(object sender, RoutedEventArgs e) {
        DialogResult = true;
    }
}
