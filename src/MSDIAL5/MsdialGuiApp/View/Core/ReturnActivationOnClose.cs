using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Threading;

namespace CompMs.App.Msdial.View.Core
{
    /// <summary>
    /// Keeps MS-DIAL in front when a sub window is closed.
    ///
    /// When the active window is closed, Windows activates its owner if it has one, and otherwise
    /// the next window in the Z order, which is often another application. Several MS-DIAL windows
    /// are shown without an owner (MS-FINDER's FSEA and substructure views, the HCA result, the
    /// progress messages, some setting dialogs), so closing one of them sent the main window behind
    /// whatever the user had open before, and they had to find MS-DIAL in the taskbar again.
    ///
    /// Rather than relying on every call site to set Owner, every window gets this check: when a
    /// window that was active closes and no MS-DIAL window took the activation, its owner, or else
    /// the main window, is activated again. The user's click on the close button is the last input
    /// the system saw, so Windows lets the application take the foreground back.
    /// </summary>
    internal static class ReturnActivationOnClose
    {
        private static readonly ConditionalWeakTable<Window, object> _hooked = new ConditionalWeakTable<Window, object>();
        private static bool _registered;

        public static void Register() {
            if (_registered) {
                return;
            }
            _registered = true;
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnWindowLoaded));
        }

        private static void OnWindowLoaded(object sender, RoutedEventArgs e) {
            if (!(sender is Window window) || !ReferenceEquals(e.OriginalSource, window)) {
                return;
            }
            if (_hooked.TryGetValue(window, out _)) {
                return;
            }
            var state = new State();
            _hooked.Add(window, state);
            window.Closing += (s, args) => state.WasActive = window.IsActive;
            window.Closed += (s, args) => OnWindowClosed(window, state);
        }

        private static void OnWindowClosed(Window window, State state) {
            var app = Application.Current;
            if (!state.WasActive || app is null || ReferenceEquals(window, app.MainWindow)) {
                return;
            }
            var owner = window.Owner;
            // Let the activation that Windows made on close settle before looking at it.
            app.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => {
                if (app.Windows.Cast<Window>().Any(w => w.IsActive)) {
                    return;
                }
                var target = IsUsable(owner) ? owner : IsUsable(app.MainWindow) ? app.MainWindow : null;
                target?.Activate();
            }));
        }

        private static bool IsUsable(Window? window) {
            return window is not null && window.IsLoaded && window.IsVisible && window.WindowState != WindowState.Minimized;
        }

        private sealed class State
        {
            public bool WasActive;
        }
    }
}
