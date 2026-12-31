using System;
using System.Windows;
using System.Windows.Threading;

namespace CompMs.App.Msdial.ViewModel.Search
{
    /// <summary>
    /// Runs a refresh on the UI dispatcher, at most once per interval for <see cref="Request"/>: a request after a pause is
    /// run at once, and requests that come sooner are gathered into one refresh at the end of the interval.
    /// <see cref="RequestNow"/> refreshes without waiting, for a single change such as a click on a check box.
    /// </summary>
    /// <remarks>
    /// A request while a refresh is already posted is left to it, as the refresh reads the filters when it runs.
    /// So the changes made in one pass, such as the lowest and highest m/z and RT set when a table opens, lead to one
    /// refresh, run as soon as the dispatcher gets to it. A quiet-period throttle would instead move that refresh later,
    /// into the first clicks on the table, where resetting the rows stops a cell edit from starting.
    /// Call the methods on the dispatcher's thread.
    /// </remarks>
    internal sealed class RefreshRateLimiter : IDisposable
    {
        private readonly Action _refresh;
        private readonly TimeSpan _minimumInterval;
        private readonly Dispatcher _dispatcher;
        private readonly DispatcherTimer _timer;
        private bool _posted;
        private bool _disposed;
        private DateTime _lastRun = DateTime.MinValue;

        public RefreshRateLimiter(Action refresh, TimeSpan minimumInterval, Dispatcher? dispatcher = null) {
            _refresh = refresh ?? throw new ArgumentNullException(nameof(refresh));
            _minimumInterval = minimumInterval;
            _dispatcher = dispatcher ?? Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
            _timer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher);
            _timer.Tick += (s, e) => Run();
        }

        /// <summary>Refreshes now after a pause, or once at the end of the interval after the last refresh.</summary>
        public void Request() {
            if (_disposed || _posted || _timer.IsEnabled) {
                return;
            }
            var wait = _lastRun + _minimumInterval - DateTime.UtcNow;
            if (wait <= TimeSpan.Zero) {
                Post();
            }
            else {
                _timer.Interval = wait;
                _timer.Start();
            }
        }

        /// <summary>Refreshes without waiting for the interval; a refresh waiting for it is done by this one.</summary>
        public void RequestNow() {
            if (_disposed || _posted) {
                return;
            }
            _timer.Stop();
            Post();
        }

        // Posted, not run here: the other changes of this pass are already queued and are taken by this refresh.
        private void Post() {
            _posted = true;
            _dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(Run));
        }

        private void Run() {
            _timer.Stop();
            _posted = false;
            if (_disposed) {
                return;
            }
            _lastRun = DateTime.UtcNow;
            _refresh();
        }

        public void Dispose() {
            _disposed = true;
            _timer.Stop();
        }
    }
}
