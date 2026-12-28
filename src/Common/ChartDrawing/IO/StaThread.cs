using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace CompMs.Graphics.IO;

internal static class StaThread
{
    /// <summary>
    /// Runs <paramref name="func"/> on a new background STA thread (WPF rendering needs one).
    /// The thread runs below normal priority so that the UI thread stays responsive while all cores are busy.
    /// </summary>
    public static Task<T> Run<T>(Func<T> func) {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => {
            try {
                completion.SetResult(func());
            }
            catch (Exception ex) {
                completion.SetException(ex);
            }
            finally {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Priority = ThreadPriority.BelowNormal;
        thread.Start();
        return completion.Task;
    }
}
