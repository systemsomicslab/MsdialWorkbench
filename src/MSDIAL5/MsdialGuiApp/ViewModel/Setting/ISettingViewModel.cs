using System;
using System.Reactive;

namespace CompMs.App.Msdial.ViewModel.Setting
{
    public interface ISettingViewModel : IDisposable
    {
        ISettingViewModel? Next(ISettingViewModel selected);
        // void Run();

        /// <summary>
        /// Whether the page has an error that has to be corrected before the run. It gives its value at once and does not end
        /// while the page is there, because the flags of all pages are combined: one that has ended gives no value any more, and
        /// the combined flag waits for it for ever. A page that is only shown, because its step does not run again, says false:
        /// its boxes cannot be corrected there, and the run goes on with the values as they are stored.
        /// </summary>
        IObservable<bool> ObserveHasErrors { get; }
        IObservable<bool> ObserveChangeAfterDecision { get; }
        IObservable<Unit> ObserveChanges { get; }
    }
}
