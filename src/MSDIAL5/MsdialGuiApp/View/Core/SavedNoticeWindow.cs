using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace CompMs.App.Msdial.View.Core
{
    /// <summary>
    /// A small note at the bottom of the main window that says the project was saved, and fades away by itself.
    /// It takes no focus and no click, so work goes on while it shows.
    /// </summary>
    internal sealed class SavedNoticeWindow : Window
    {
        private static SavedNoticeWindow? _shown;

        private SavedNoticeWindow(Window owner, string text) {
            Owner = owner;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            IsHitTestVisible = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            Content = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x30, 0x30, 0x30)),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(16, 8, 16, 8),
                Child = new TextBlock { Text = text, Foreground = Brushes.White, FontSize = 13, },
            };
            Loaded += (s, e) => PlaceAtBottomOf(owner);
        }

        public static void Show(Window owner, string text) {
            if (owner is null || !owner.IsLoaded || owner.WindowState == WindowState.Minimized) {
                return;
            }
            // A save made just after another replaces its note instead of stacking a second one.
            _shown?.Close();
            var notice = new SavedNoticeWindow(owner, text);
            _shown = notice;
            notice.Closed += (s, e) => { if (ReferenceEquals(_shown, notice)) _shown = null; };
            try {
                notice.Show();
            }
            catch (InvalidOperationException) {
                // The main window closed meanwhile; there is nothing to show the note over.
                return;
            }

            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5), };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(500));
                fade.Completed += (_, __) => notice.Close();
                notice.BeginAnimation(OpacityProperty, fade);
            };
            timer.Start();
        }

        private void PlaceAtBottomOf(Window owner) {
            var ownerLeft = owner.WindowState == WindowState.Maximized ? 0 : owner.Left;
            var ownerTop = owner.WindowState == WindowState.Maximized ? 0 : owner.Top;
            var ownerWidth = owner.WindowState == WindowState.Maximized ? SystemParameters.WorkArea.Width : owner.ActualWidth;
            var ownerHeight = owner.WindowState == WindowState.Maximized ? SystemParameters.WorkArea.Height : owner.ActualHeight;
            Left = ownerLeft + (ownerWidth - ActualWidth) / 2;
            Top = ownerTop + ownerHeight - ActualHeight - 60;
        }
    }
}
