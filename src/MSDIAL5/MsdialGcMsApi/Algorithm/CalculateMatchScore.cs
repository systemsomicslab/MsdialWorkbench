using CompMs.Common.Algorithm.Scoring;
using CompMs.Common.Components;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.Interfaces;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Utility;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace CompMs.MsdialGcMsApi.Algorithm
{
    public sealed class CalculateMatchScore
    {
        private readonly MsRefSearchParameterBase _searchParameter;
        private readonly MoleculeMsReference[] _mspDB;
        private readonly int _firstKnownRetention;
        private readonly string _annotatorID;
        // Required rather than defaulted: the two retention-index scales differ by a factor of
        // about 390, so a match cap chosen for one is meaningless on the other, and a new call
        // site should have to say which it is.
        private readonly RiCompoundType _riCompoundType;

        public CalculateMatchScore(DataBaseItem<MoleculeDataBase>? mspDB, MsRefSearchParameterBase searchParameter, RetentionType retentionType, RiCompoundType riCompoundType) {
            _searchParameter = searchParameter;
            RetentionType = retentionType;
            _riCompoundType = riCompoundType;
            if (retentionType is not (RetentionType.RT or RetentionType.RI)) {
                throw new ArgumentOutOfRangeException(nameof(retentionType));
            }
            _mspDB = mspDB?.DataBase.Database.OrderBy(RetentionSortValue).ToArray()
                ?? Array.Empty<MoleculeMsReference>();
            _firstKnownRetention = FindRetentionBoundary(0, 0d, 0d, upperBound: true);
            _annotatorID = mspDB?.Pairs.FirstOrDefault()?.AnnotatorID;
            _dataBaseSource = mspDB?.DataBase.DataBaseSource ?? DataBaseSource.None;
        }

        private CalculateMatchScore(MoleculeMsReference[] mspDB, int firstKnownRetention, MsRefSearchParameterBase searchParameter, RetentionType retentionType, string annotatorID, RiCompoundType riCompoundType, DataBaseSource dataBaseSource) {
            _searchParameter = searchParameter;
            RetentionType = retentionType;
            _mspDB = mspDB;
            _firstKnownRetention = firstKnownRetention;
            _annotatorID = annotatorID;
            _riCompoundType = riCompoundType;
            _dataBaseSource = dataBaseSource;
        }

        // What kind of EI library this is. Wiley, NIST and MassBank are acquired; NEIMS and its kin
        // generate their spectra from structures. MS-DIAL searches them identically and the evidence
        // record is the only place the difference is stated.
        private readonly DataBaseSource _dataBaseSource;

        public MsRefSearchParameterBase CopySearchParameter() => new MsRefSearchParameterBase(_searchParameter);

        public RetentionType RetentionType { get; }

        public bool LibraryIsEmpty => _mspDB.Length == 0;

        public IReadOnlyList<MoleculeMsReference> GetCandidateReferences(IMSScanProperty scan) {
            return GetCandidateRanges(RetentionSortValue(scan), Tolerance)
                .SelectMany(range => Enumerable.Range(range.Start, range.End - range.Start))
                .Select(index => _mspDB[index])
                .ToArray();
        }

        private float Tolerance {
            get {
                var tolerance = RetentionType == RetentionType.RI ? _searchParameter.RiTolerance : _searchParameter.RtTolerance;
                if (!(tolerance >= 0f)) {
                    throw new ArgumentOutOfRangeException(RetentionType == RetentionType.RI
                        ? nameof(_searchParameter.RiTolerance) : nameof(_searchParameter.RtTolerance));
                }
                return tolerance;
            }
        }

        private IEnumerable<(int Start, int End)> GetCandidateRanges(double retention, double tolerance) {
            if (!_searchParameter.IsUseTimeForAnnotationFiltering || retention == 0d || double.IsPositiveInfinity(tolerance)) {
                yield return (0, _mspDB.Length);
                yield break;
            }

            // The missing values occupy the prefix of the sorted library. The known values
            // use the same strict window as the original library search.
            if (_firstKnownRetention > 0) {
                yield return (0, _firstKnownRetention);
            }
            if (tolerance > 0d) {
                yield return RetrieveMspBounds(retention, tolerance);
            }
        }

        private int FindRetentionBoundary(int start, double query, double offset, bool upperBound) {
            var end = _mspDB.Length;
            while (start < end) {
                var middle = start + (end - start) / 2;
                var difference = RetentionSortValue(_mspDB[middle]) - query;
                if (difference < offset || (upperBound && difference == offset)) {
                    start = middle + 1;
                }
                else {
                    end = middle;
                }
            }
            return start;
        }

        private double RetentionSortValue(IMSScanProperty scan) {
            var value = (RetentionType == RetentionType.RI ? scan.ChromXs?.RI?.Value : scan.ChromXs?.RT?.Value) ?? 0d;
            return RetentionMatchPolicy.IsValidRetentionValue(value) ? value : 0d;
        }

        /// <summary>The widest retention difference that can count as a match on the active axis.</summary>
        private double RetentionMatchTolerance {
            get {
                switch (RetentionType) {
                    case RetentionType.RI:
                        return RetentionMatchPolicy.EffectiveRetentionIndexTolerance(_searchParameter.RiTolerance, _riCompoundType);
                    case RetentionType.RT:
                        return RetentionMatchPolicy.EffectiveRetentionTimeTolerance(_searchParameter.RtTolerance);
                    default:
                        throw new Exception($"Unknown {nameof(RetentionType)}: {RetentionType}");
                }
            }
        }

        public MoleculeMsReference Reference(MsScanMatchResult result) {
            return _mspDB[result.LibraryIDWhenOrdered];
        }

        public IEnumerable<MsScanMatchResult> CalculateMatches(IMSScanProperty msScan) => CalculateMatches(msScan, default);

        public IEnumerable<MsScanMatchResult> CalculateMatches(IMSScanProperty msScan, CancellationToken token) {
            token.ThrowIfCancellationRequested();
            if (LibraryIsEmpty) {
                yield break;
            }
            var rValue = RetentionSortValue(msScan);
            var normMSScanProp = DataAccess.GetNormalizedMSScanProperty(msScan, _searchParameter);

            var tolerance = Tolerance;
            foreach (var (startID, endID) in GetCandidateRanges(rValue, tolerance)) {
                for (var i = startID; i < endID; i++) {
                    token.ThrowIfCancellationRequested();
                    var refQuery = _mspDB[i];
                    var result = MsScanMatching.CompareEIMSScanProperties(normMSScanProp, refQuery, _searchParameter, RetentionType == RetentionType.RI, RetentionMatchTolerance);
                    result.LibraryIDWhenOrdered = i;
                    result.AnnotatorID = _annotatorID;
                    // Recorded here and not inside CompareEIMSScanProperties: that function is also
                    // how GcmsPeakJoiner compares two SAMPLE spectra to each other during alignment,
                    // where there is no reference at all and "a reference spectrum was compared"
                    // would be false. This is the caller that knows -- an EI entry from an acquired
                    // MSP library -- and it is the single funnel for the whole GC-MS mode.
                    //
                    // This value does survive a GC-MS session. The primary store is MessagePack:
                    // the container reaches SpectrumFeatureCollection through AnnotatedMSDecResult,
                    // whose hand-written formatter serialises MsScanMatchResultContainer with the
                    // standard resolver, so every [Key] member is kept. That is the copy the
                    // exporter reads (AnnotatedMSDecResult.MatchResults.Representative, in
                    // GcmsAnalysisMetadataAccessor) and the copy alignment merges in
                    // DataObjConverter.
                    //
                    // The .dcl block is a second, lossy copy of the same annotation: it carries
                    // only numeric scores, IDs and booleans, so MSDecResult.MspBasedMatchResult and
                    // the legacy MSRawID2MspBasedMatchResult dictionary built from it come back
                    // with no evidence. Pinned by ADclRoundTripDiscardsTheEvidenceSource. Do not
                    // try to extend that layout: its record size comes from a hand-written member
                    // list with no version gate, so one more field makes every existing .dcl
                    // unreadable.
                    //
                    // Through ForDatabaseMatch rather than asserting ReferenceSpectrum here, so that
                    // "the spectra in this library were acquired" is decided in one place for every
                    // mode instead of twice. GC-MS is always metabolomics, so the omics branch is
                    // not in play; what this buys is the library-quality question.
                    result.EvidenceSource = AnnotationEvidence.ForDatabaseMatch(
                        result.MeasuredTerms, TargetOmics.Metabolomics, _dataBaseSource);
                    yield return result;
                }
            }
        }

        private (int, int) RetrieveMspBounds(double rValue, double tolerance) {
            var start = FindRetentionBoundary(_firstKnownRetention, rValue, -tolerance, upperBound: true);
            var end = FindRetentionBoundary(start, rValue, tolerance, upperBound: false);
            return (start, end);
        }

        public CalculateMatchScore With(MsRefSearchParameterBase searchParameter) {
            return new CalculateMatchScore(_mspDB, _firstKnownRetention, searchParameter, RetentionType, _annotatorID, _riCompoundType, _dataBaseSource);
        }
    }
}
