using CompMs.Common.Algorithm.Scoring;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.DataObj;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.App.Msdial.Model.Search
{
    public sealed class CompoundSearcherCollection
    {
        private readonly IReadOnlyList<CompoundSearcher> _items;

        public CompoundSearcherCollection(IEnumerable<CompoundSearcher> items) {
            if (items is null) {
                throw new ArgumentNullException(nameof(items));
            }

            _items = items as IReadOnlyList<CompoundSearcher> ?? items.ToList();
        }

        public IReadOnlyList<CompoundSearcher> Items => _items;

        public Ms2ScanMatching? GetMs2ScanMatching(MsScanMatchResult? result) {
            var parameter = GetSearchParameter(result);
            if (parameter is null) {
                return null;
            }
            return new Ms2ScanMatching(parameter);
        }

        /// <summary>The search parameter of the annotator that gave <paramref name="result"/>; null when none of these annotators gave it.</summary>
        public MsRefSearchParameterBase? GetSearchParameter(MsScanMatchResult? result) {
            return _items.FirstOrDefault(item => item.Id == result?.AnnotatorID)?.MsRefSearchParameter;
        }

        public static CompoundSearcherCollection BuildSearchers(DataBaseStorage databases, DataBaseMapper mapper) {
            var metabolomicsSearchers = databases
                .MetabolomicsDataBases
                .SelectMany(db => db.Pairs)
                .Select(pair => new CompoundSearcher(pair.AnnotationQueryFactory, mapper));
            var lipidomicsSearchers = databases
                .EadLipidomicsDatabases
                .SelectMany(db => db.Pairs)
                .Select(pair => new CompoundSearcher(pair.AnnotationQueryFactory, mapper));
            return new CompoundSearcherCollection(metabolomicsSearchers.Concat(lipidomicsSearchers));
        }
    }
}
