using CompMs.CommonMVVM;
using CompMs.MsdialCore.DataObj;
using Reactive.Bindings;
using System;
using System.Collections.Generic;

namespace CompMs.App.Msdial.Model.Table
{
    public interface IPeakSpotTableModelBase
    {
        IReadOnlyList<object> PeakSpots { get; }

        IReactiveProperty Target { get; }
        PeakSpotTagRegistry CurationTags { get; }
        void MarkAllAsConfirmed(IEnumerable<object> peakSpots);
        void MarkAllAsUnconfirmed(IEnumerable<object> peakSpots);
        void SwitchTag(PeakSpotTag tag);
    }

    internal abstract class PeakSpotTableModelBase<T> : DisposableModelBase, IPeakSpotTableModelBase where T: class
    {
        private readonly IReactiveProperty<T?> _target;

        public PeakSpotTableModelBase(IReadOnlyList<T> peakSpots, IReactiveProperty<T?> target) {
            PeakSpots = peakSpots ?? throw new ArgumentNullException(nameof(peakSpots));
            _target = target ?? throw new ArgumentNullException(nameof(target));
        }

        public PeakSpotTagRegistry CurationTags { get; internal set; } = new();
        protected IReadOnlyList<T> PeakSpots { get; }

        IReadOnlyList<object> IPeakSpotTableModelBase.PeakSpots => PeakSpots;
        IReactiveProperty IPeakSpotTableModelBase.Target => _target;
        public abstract void MarkAllAsConfirmed(IEnumerable<object> peakSpots);
        public abstract void MarkAllAsUnconfirmed(IEnumerable<object> peakSpots);
        public abstract void SwitchTag(PeakSpotTag tag);
    }
}
