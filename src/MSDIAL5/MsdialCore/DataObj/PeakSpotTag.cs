using System;
using System.Collections.Generic;

namespace CompMs.MsdialCore.DataObj
{
    public sealed class PeakSpotTag : IEquatable<PeakSpotTag>
    {
        private static readonly Dictionary<int, PeakSpotTag> ID_TO_TYPES = new Dictionary<int, PeakSpotTag>();

        /*
         * When adding a new type, please be careful not to duplicate the ID.
         * When deleting a type, make sure that the ID is not used in the future.
         */
        public static PeakSpotTag CONFIRMED { get; } = new PeakSpotTag("Confirmed", 1);
        public static PeakSpotTag LOW_QUALITY_SPECTRUM { get; } = new PeakSpotTag("Low quality spectrum", 2);
        public static PeakSpotTag MISANNOTATION { get; } = new PeakSpotTag("Misannotation", 3);
        public static PeakSpotTag COELUTION { get; } = new PeakSpotTag("Coelution (mixed spectra)", 4);
        public static PeakSpotTag OVERANNOTATION { get; } = new PeakSpotTag("Overannotation", 5);

        public static PeakSpotTag LIPID_RT_CHECK_PASSED { get; } = new PeakSpotTag("Lipid RT check passed", 6);

        private PeakSpotTag(string label, int id, bool builtIn = true) {
            Label = label;
            Id = id;
            if (builtIn) {
                ID_TO_TYPES.Add(id, this);
            }
        }

        internal static PeakSpotTag CreateCustom(int id, string label) {
            return new PeakSpotTag(label, id, builtIn: false);
        }

        public string Label { get; }
        public int Id { get; }
        public static PeakSpotTag SUSPECTED_IN_SOURCE_FRAGMENT { get; } = new PeakSpotTag("Suspected in-source fragment", 7);
        public bool IsAutomatic => Id == LIPID_RT_CHECK_PASSED.Id || Id == SUSPECTED_IN_SOURCE_FRAGMENT.Id;

        public override string ToString() {
            return Label;
        }

        public bool Equals(PeakSpotTag? other) => other is not null && Id == other.Id;
        public override bool Equals(object? obj) => obj is PeakSpotTag tag && Equals(tag);
        public override int GetHashCode() => Id;

        internal static PeakSpotTag GetById(int id) {
            return ID_TO_TYPES.TryGetValue(id, out var type) ? type : null;
        }

        public static IEnumerable<PeakSpotTag> AllTypes() {
            return ID_TO_TYPES.Values;
        }
    }
}
