using Reactive.Bindings.Extensions;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Reactive;
using System.Reactive.Linq;

namespace CompMs.App.Msdial.Model.Core
{
    /// <summary>
    /// A result that can be edited by hand after processing, such as a sample's peaks or an alignment result: names,
    /// comments, tags, annotations and peaks edited in the manual peak editor.
    /// </summary>
    internal interface IDataChangeSource
    {
        /// <summary>
        /// Ticks whenever a peak spot of the result is changed, added or removed. It also ticks for a change that leaves
        /// a value as it was, so it says that the result may differ from the saved one, never that it does not.
        /// </summary>
        IObservable<Unit> DataChanged { get; }
    }

    internal static class DataChangeObservable
    {
        /// <summary>Ticks when an element of <paramref name="items"/> raises a property change, and when one is added or removed.</summary>
        public static IObservable<Unit> OfElements<T>(ReadOnlyObservableCollection<T> items) where T : class, INotifyPropertyChanged {
            return Observable.Merge(
                items.ObserveElementPropertyChanged().Select(_ => Unit.Default),
                items.CollectionChangedAsObservable().Select(_ => Unit.Default));
        }

        /// <inheritdoc cref="OfElements{T}(ReadOnlyObservableCollection{T})"/>
        public static IObservable<Unit> OfElements<T>(ObservableCollection<T> items) where T : class, INotifyPropertyChanged {
            return Observable.Merge(
                items.ObserveElementPropertyChanged().Select(_ => Unit.Default),
                items.CollectionChangedAsObservable().Select(_ => Unit.Default));
        }
    }
}
