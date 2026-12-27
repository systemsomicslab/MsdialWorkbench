using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CompMs.App.Msdial.View.Setting
{
    /// <summary>
    /// Interaction logic for IdentitySettingView.xaml
    /// </summary>
    public partial class IdentifySettingView : UserControl
    {
        public IdentifySettingView() {
            InitializeComponent();
        }

        /// <summary>
        /// The lists and the settings of a library have scroll viewers of their own. They are as high as their content here,
        /// but they would still keep the mouse wheel, and the page around this view would not move.
        /// </summary>
        private void PassMouseWheelToPage(object sender, MouseWheelEventArgs e) {
            var element = e.OriginalSource as DependencyObject;
            while (element is Visual && element != sender) {
                if (element is ScrollViewer { ScrollableHeight: > 0 } or ComboBox) {
                    return;
                }
                element = VisualTreeHelper.GetParent(element);
            }
            if (element == sender) {
                e.Handled = true;
                RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, });
            }
        }
    }
}
