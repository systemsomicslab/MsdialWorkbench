using CompMs.Common.Enum;
using CompMs.CommonMVVM;
using CompMs.MsdialCore.DataObj;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.App.Msdial.ViewModel.PeakCuration
{
    /// <summary>Whether one sample is in the subset that the Aligned chromatogram modification window integrates.</summary>
    public sealed class SampleInclusion : BindableBase
    {
        public bool Include {
            get => _include;
            set => SetProperty(ref _include, value);
        }
        private bool _include = true;
    }

    /// <summary>A set of samples the person can tick or untick at once: all of them, a file class, a file type or a batch.</summary>
    public sealed class SampleGroup
    {
        private readonly Func<AnalysisFileBean, bool> _contains;

        public SampleGroup(string label, Func<AnalysisFileBean, bool> contains) {
            Label = label;
            _contains = contains;
        }

        public string Label { get; }

        public bool Contains(AnalysisFileBean file) => _contains(file);

        public override string ToString() => Label;
    }

    /// <summary>
    /// The samples ticked for integration in the Aligned chromatogram modification window, one
    /// <see cref="SampleInclusion"/> per file. It lives as long as the alignment's chart, so picking
    /// another peak spot, or closing and opening the window again, keeps the ticks. It is not saved
    /// in the project.
    /// </summary>
    public sealed class SampleSubsetLegacy
    {
        private readonly Dictionary<int, SampleInclusion> _inclusions;

        public SampleSubsetLegacy(IEnumerable<AnalysisFileBean> files) {
            if (files is null) {
                throw new ArgumentNullException(nameof(files));
            }
            Files = files.ToList();
            _inclusions = Files.GroupBy(f => f.AnalysisFileId).ToDictionary(g => g.Key, _ => new SampleInclusion());
        }

        /// <summary>Every file of the alignment, the ones left out of the project's analysis too.</summary>
        public IReadOnlyList<AnalysisFileBean> Files { get; }

        public SampleInclusion For(AnalysisFileBean file) {
            if (!_inclusions.TryGetValue(file.AnalysisFileId, out var inclusion)) {
                _inclusions[file.AnalysisFileId] = inclusion = new SampleInclusion();
            }
            return inclusion;
        }

        public bool IsIncluded(AnalysisFileBean file) => For(file).Include;

        /// <summary>Ticks (or unticks) every sample of the group; the others keep their ticks.</summary>
        public void Set(SampleGroup group, bool include) {
            foreach (var file in Files.Where(group.Contains)) {
                For(file).Include = include;
            }
        }

        /// <summary>Ticks the samples of the group and unticks every other sample.</summary>
        public void Only(SampleGroup group) {
            foreach (var file in Files) {
                For(file).Include = group.Contains(file);
            }
        }

        /// <summary>
        /// The groups to choose from: all samples, then each file class (in <paramref name="classOrder"/>,
        /// the order of the file class settings), each file type and each batch of the analysed files. A
        /// kind is left out when every file shares one value, since that group is all samples.
        /// </summary>
        public IReadOnlyList<SampleGroup> Groups(IEnumerable<string> classOrder) {
            var files = Files.Where(f => f.AnalysisFileIncluded).ToList();
            var groups = new List<SampleGroup> { new SampleGroup("All samples", _ => true) };

            var usedClasses = files.Select(f => f.AnalysisFileClass).Distinct().ToList();
            if (usedClasses.Count > 1) {
                var ordered = classOrder.Where(usedClasses.Contains).Distinct().ToList();
                ordered.AddRange(usedClasses.Except(ordered));
                groups.AddRange(ordered.Select(c => new SampleGroup($"Class: {c}", f => f.AnalysisFileClass == c)));
            }

            var types = files.Select(f => f.AnalysisFileType).Distinct().OrderBy(t => t).ToList();
            if (types.Count > 1) {
                groups.AddRange(types.Select(t => new SampleGroup($"Type: {t}", f => f.AnalysisFileType == t)));
            }

            var batches = files.Select(f => f.AnalysisBatch).Distinct().OrderBy(b => b).ToList();
            if (batches.Count > 1) {
                groups.AddRange(batches.Select(b => new SampleGroup($"Batch: {b}", f => f.AnalysisBatch == b)));
            }
            return groups;
        }
    }
}
