using CompMs.Graphics.IO;
using CompMs.Graphics.Window;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CompMs.App.Msdial.View.MsResult
{
    /// <summary>
    /// Interaction logic for AccumulatedSpecificExperimentMS2SpectrumView.xaml
    /// </summary>
    public partial class AccumulatedSpecificExperimentMS2SpectrumView : UserControl
    {
        public AccumulatedSpecificExperimentMS2SpectrumView() {
            InitializeComponent();
        }

        private async void BatchSaveViews(object sender, System.Windows.RoutedEventArgs e) {
            var sfd = new SelectFolderDialog
            {
                Title = "Select folder to save images",
            };
            if (sfd.ShowDialog() != DialogResult.OK) {
                return;
            }
            var folderPath = sfd.SelectedPath;
            var encoder = new PngEncoder();
            var converter = ((FrameworkElement)Content).Resources["AttatchHeader"] as IVisualConverter ?? NoneVisualConverter.Instance;
            // Capture all views first; they are rendered and encoded in the background.
            var saves = new List<(string Path, Task<byte[]> Encoding)>();
            foreach (var (name, file) in new[] { ("Spectrum", "spectrum.png"), ("Chromatogram", "chromatogram.png"), ("Search", "search.png") }) {
                if (FindChild<FrameworkElement>(this, name) is { } view) {
                    saves.Add((Path.Combine(folderPath, file), encoder.EncodeAsync(converter.Convert(view))));
                }
            }
            foreach (var (path, encoding) in saves) {
                File.WriteAllBytes(path, await encoding);
            }
        }

        public static T? FindChild<T>(DependencyObject parent, string childName) where T : DependencyObject
        {  
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T && (child as FrameworkElement)?.Name == childName)
                    return (T)child;

                var foundChild = FindChild<T>(child, childName);
                if (foundChild != null)
                    return foundChild;
            }

            return null;
        }
    }
}
