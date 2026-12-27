using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Interfaces;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Utility;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace CompMs.MsdialCore.Algorithm.Annotation
{
    public class AnnotationQuery : IAnnotationQuery<MsScanMatchResult>, ICancellableAnnotationQuery
    {
        private readonly IMatchResultFinder<AnnotationQuery, MsScanMatchResult> _finder;
        private readonly bool _ignoreIsotopicPeak;
        private readonly Func<int, IReadOnlyList<IsotopicPeak>?>? _isotopeReader;

        /// <param name="isotopeReader">Reads the isotopic peaks for a charge above one. Without it they are not compared with such library ions.</param>
        public AnnotationQuery(
            IMSIonProperty property,
            IMSScanProperty scan,
            IReadOnlyList<IsotopicPeak> isotopes,
            IonFeatureCharacter ionFeature,
            MsRefSearchParameterBase parameter,
            IMatchResultFinder<AnnotationQuery, MsScanMatchResult> finder,
            bool ignoreIsotopicPeak = true,
            Func<int, IReadOnlyList<IsotopicPeak>?>? isotopeReader = null) {
            if (property is null) {
                throw new ArgumentNullException(nameof(property));
            }
            if (scan is null) {
                throw new ArgumentNullException(nameof(scan));
            }
            if (parameter is null) {
                throw new ArgumentNullException(nameof(parameter));
            }
            Property = property;
            Scan = scan;
            Isotopes = isotopes;
            Parameter = parameter;
            _finder = finder;
            _ignoreIsotopicPeak = ignoreIsotopicPeak;
            _isotopeReader = isotopeReader;
            IonFeature = ionFeature;
        }

        public IMSIonProperty Property { get; }
        public IMSScanProperty Scan { get; }
        public IMSScanProperty NormalizedScan {
            get {
                if (_normalizedScan is null) {
                    _normalizedScan = DataAccess.GetNormalizedMSScanProperty(Scan, Parameter);
                }
                return _normalizedScan;
            }
        }
        private MSScanProperty _normalizedScan;
        public IReadOnlyList<IsotopicPeak> Isotopes { get; }
        public IonFeatureCharacter IonFeature { get; }
        public MsRefSearchParameterBase Parameter { get; }

        public CancellationToken CancellationToken { get; set; }

        public IReadOnlyList<IsotopicPeak>? GetIsotopes(AdductIon? adduct) {
            return adduct is { ChargeNumber: > 1 } ? _isotopeReader?.Invoke(adduct.ChargeNumber) : Isotopes;
        }

        public IEnumerable<MsScanMatchResult> FindCandidates(bool forceFind = false) {
            CancellationToken.ThrowIfCancellationRequested();
            if (_finder == null || !forceFind && _ignoreIsotopicPeak && !IonFeature.IsMonoIsotopicIon) {
                return Enumerable.Empty<MsScanMatchResult>();
            }
            return _finder.FindCandidates(this);
        }
    }
}
