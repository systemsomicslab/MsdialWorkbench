using CompMs.Common.MessagePack;
using CompMs.MsdialCore.DataObj;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace CompMs.MsdialCore.Parser
{
    public static class MsdialPeakSerializer
    {
        public static void SaveChromatogramPeakFeatures(string file, List<ChromatogramPeakFeature> chromPeakFeatures, PeakSpotTagRegistry? projectTags = null) {
            MessagePackHandler.SaveToFile<List<ChromatogramPeakFeature>>(chromPeakFeatures, file);
            var tagfile = Path.Combine(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file) + "_tags.xml");
            var doc = PeakSpotTagXml.Create(chromPeakFeatures.SelectMany(Flatten), peak => peak.MasterPeakID, peak => peak.TagCollection, projectTags);
            doc.Save(tagfile);
        }

        public static List<ChromatogramPeakFeature> LoadChromatogramPeakFeatures(string file, PeakSpotTagRegistry? projectTags = null) {
            var peaks = MessagePackHandler.LoadFromFile<List<ChromatogramPeakFeature>>(file);
            var tagfile = Path.Combine(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file) + "_tags.xml");
            if (File.Exists(tagfile)) {
                var doc = XElement.Load(tagfile);
                PeakSpotTagXml.Apply(doc, peaks.SelectMany(Flatten), peak => peak.MasterPeakID, peak => peak.TagCollection, projectTags);
            }
            return peaks;
        }

        private static IEnumerable<ChromatogramPeakFeature> Flatten(ChromatogramPeakFeature peak) {
            return (peak.DriftChromFeatures?.SelectMany(Flatten) ?? Enumerable.Empty<ChromatogramPeakFeature>()).Prepend(peak);
        }
    }
}
