using CompMs.Common.Components;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialCore.Parser;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace CompMs.MsdialCore.DataObj.Tests
{
    /// <summary>
    /// The "_tags.xml" files with tag provenance (addendum B1): a Source attribute on a tool's tag and Suppressed elements,
    /// round-tripped through the peak serializer and the alignment container, and compatible both ways with MS-DIAL
    /// before provenance.
    /// </summary>
    /// <remarks>
    /// "The old logic" below is the reading and writing code of MsdialPeakSerializer and AlignmentResultContainer as it
    /// was before provenance (master 1cb207a44), copied verbatim, so that the tests say what an older MS-DIAL does with a
    /// file this version writes, and what this version does with a file an older one wrote.
    /// </remarks>
    [TestClass]
    public class PeakSpotTagXmlTests
    {
        private const string Tool = "MsdialLipidRtCheck/1.0";
        private const string Agent = "Agent/curator/2";

        private string _scratch = null!;

        [TestInitialize]
        public void Initialize() {
            _scratch = Path.Combine(Path.GetTempPath(), $"msdial-tags-{Guid.NewGuid():N}");
            Directory.CreateDirectory(_scratch);
        }

        [TestCleanup]
        public void Cleanup() {
            if (Directory.Exists(_scratch)) {
                Directory.Delete(_scratch, recursive: true);
            }
        }

        [TestMethod]
        public void ProteomicsAnnotationSavesTheCurrentProjectTagDefinitions() {
            var registry = new PeakSpotTagRegistry();
            var custom = registry.Create("First review", "1");
            var file = new AnalysisFileBean {
                PeakAreaBeanInformationFilePath = Path.Combine(_scratch, "proteomics.pai"),
                CurationTags = registry,
            };
            var peak = Peak(0);
            peak.TagCollection.Select(custom.Tag, Agent);
            file.SaveChromatogramPeakFeatures([peak]);
            registry.UpdateDisplay(custom.Id, "Second review", "2");

            new ProteomeDataAnnotator().ResetPeptideAnnotationInformationByPEPScore(
                file, [], new FacadeMatchResultEvaluator(), new ProteomicsParameter());

            var saved = MsdialPeakSerializer.LoadChromatogramPeakFeatures(file.PeakAreaBeanInformationFilePath).Single();
            Assert.AreEqual("Second review", saved.TagCollection.FindResultDefinition(custom.Id)?.Label);
            Assert.AreEqual(Agent, saved.TagCollection.GetSource(custom.Tag));
        }

        [TestMethod]
        public void PeakTagsRoundTripWithSourcesAndSuppressions() {
            var peaks = new List<ChromatogramPeakFeature> { Peak(0), Peak(1), Peak(2), Peak(3) };
            peaks[0].TagCollection.Select(PeakSpotTag.MISANNOTATION);
            peaks[0].TagCollection.Select(PeakSpotTag.LIPID_RT_CHECK_PASSED, Tool);
            peaks[1].TagCollection.Suppress(PeakSpotTag.CONFIRMED);
            peaks[2].TagCollection.Select(PeakSpotTag.CONFIRMED, Agent);
            peaks[2].TagCollection.Suppress(PeakSpotTag.COELUTION, Agent);
            var file = Path.Combine(_scratch, "sample.pai");

            MsdialPeakSerializer.SaveChromatogramPeakFeatures(file, peaks);
            var loaded = MsdialPeakSerializer.LoadChromatogramPeakFeatures(file);

            AssertSameTags(peaks.Select(p => p.TagCollection).ToList(), loaded.Select(p => p.TagCollection).ToList());
            Assert.AreEqual(Tool, loaded[0].TagCollection.GetSource(PeakSpotTag.LIPID_RT_CHECK_PASSED));
            Assert.IsNull(loaded[0].TagCollection.GetSource(PeakSpotTag.MISANNOTATION));
            Assert.IsTrue(loaded[1].TagCollection.IsSuppressed(PeakSpotTag.CONFIRMED), "a peak with only a suppression is written and read");
            Assert.AreEqual(PeakSpotTagCollection.PersonSource, loaded[1].TagCollection.GetSuppressionSource(PeakSpotTag.CONFIRMED));
            Assert.AreEqual(Agent, loaded[2].TagCollection.GetSuppressionSource(PeakSpotTag.COELUTION));
            Assert.IsFalse(loaded[3].TagCollection.HasEntries());
        }

        [TestMethod]
        public void AnalysisLegacyRtConfirmationMigratesAndKeepsManualConfirmation() {
            var file = Path.Combine(_scratch, "legacy.pai");
            MsdialPeakSerializer.SaveChromatogramPeakFeatures(file, new List<ChromatogramPeakFeature> { Peak(1), Peak(2) });
            XElement.Parse("""
                <PeakSpotTags><Peaks>
                    <Peak Id="1"><Tag Source="MsdialLipidRtCheck/0.9">1</Tag><Tag>1</Tag><Tag>3</Tag></Peak>
                    <Peak Id="2"><Tag Source="Agent/curator/2">1</Tag></Peak>
                </Peaks></PeakSpotTags>
                """).Save(Path.Combine(_scratch, "legacy_tags.xml"));

            var migrated = MsdialPeakSerializer.LoadChromatogramPeakFeatures(file);
            MsdialPeakSerializer.SaveChromatogramPeakFeatures(file, migrated);
            var reopened = MsdialPeakSerializer.LoadChromatogramPeakFeatures(file);

            var tags = reopened[0].TagCollection;
            var rtPass = tags.Selected.Single(tag => tag.Label == "Lipid RT check passed");
            Assert.AreEqual(6, rtPass.Id);
            Assert.AreEqual("MsdialLipidRtCheck/0.9", tags.GetSource(rtPass));
            Assert.IsTrue(tags.IsSelected(PeakSpotTag.CONFIRMED));
            Assert.IsNull(tags.GetSource(PeakSpotTag.CONFIRMED));
            Assert.IsTrue(tags.IsSelected(PeakSpotTag.MISANNOTATION));
            Assert.AreEqual(Agent, reopened[1].TagCollection.GetSource(PeakSpotTag.CONFIRMED));
            AssertSameTags(migrated.Select(peak => peak.TagCollection).ToList(), reopened.Select(peak => peak.TagCollection).ToList());
        }

        [TestMethod]
        public void LegacyRegistryAddsFragmentStatusAndBothSidecarsPersistItsSource() {
            var legacy = new PeakSpotTagRegistry().Snapshot().Where(d => d.Id <= 6)
                .Append(new PeakSpotTagDefinition(1000, "Legacy", "L"));
            var registry = new PeakSpotTagRegistry(legacy);
            var tag = PeakSpotTag.SUSPECTED_IN_SOURCE_FRAGMENT;
            Assert.AreEqual(7, tag.Id);
            Assert.IsTrue(registry.Find(7).IsAutomatic);
            Assert.AreEqual("IF", registry.Find(7).Glyph);
            var custom = registry.Find(1000).Tag;
            Assert.IsFalse(custom.IsAutomatic);
            Assert.AreEqual("Legacy", custom.Label);

            var peaks = new List<ChromatogramPeakFeature> { Peak(0), Peak(1) };
            peaks[0].PeakID = 40;
            peaks[1].PeakID = 12;
            var spots = new ObservableCollection<AlignmentSpotProperty> { Spot(0), Spot(1) };
            peaks[0].PeakCharacter.PeakLinks.Add(new LinkedPeakFeature { LinkedPeakID = 12, Character = Common.Enum.PeakLinkFeatureEnum.FoundInUpperMsMs, InSourceFragment = InSourceFragmentEvidence.Likely });
            spots[0].AlignedPeakProperties.Add(new AlignmentChromPeakFeature { PeakID = 40, PeakCharacter = peaks[0].PeakCharacter });
            peaks[0].TagCollection.SelectByPerson(custom);
            InSourceFragmentTag.Refresh(peaks);
            InSourceFragmentTag.Refresh(spots);
            var path = Path.Combine(_scratch, "analysis.pai");
            var file = new AlignmentFileBean { FilePath = Path.Combine(_scratch, "aligned.arf"), CurationTags = registry };
            MsdialPeakSerializer.SaveChromatogramPeakFeatures(path, peaks, registry);
            new AlignmentResultContainer { AlignmentSpotProperties = spots }.Save(file);
            foreach (var name in new[] { "analysis_tags.xml", "aligned_tags.xml" }) {
                var xml = XElement.Load(Path.Combine(_scratch, name));
                Assert.AreEqual("7", xml.Descendants("Tag").Single(t => (string)t.Attribute("Source") == InSourceFragmentTag.Source).Value);
            }
            var reopened = MsdialPeakSerializer.LoadChromatogramPeakFeatures(path, registry);
            Assert.IsTrue(reopened[0].TagCollection.IsSelected(custom));
            var full = AlignmentResultContainer.Load(file);
            var lazy = AlignmentResultContainer.LoadLazy(file);
            lazy.LoadAlginedPeakPropertiesTask.Wait();
            foreach (var tags in new[] { reopened[0].TagCollection, full.AlignmentSpotProperties[0].TagCollection, lazy.AlignmentSpotProperties[0].TagCollection }) {
                Assert.IsTrue(tags.IsSelected(tag));
                Assert.AreEqual(InSourceFragmentTag.Source, tags.GetSource(tag));
            }
        }

        [TestMethod]
        public void AlignmentTagsRoundTripWithSourcesAndSuppressions() {
            var spots = new[] { Spot(0), Spot(1), Spot(2) };
            spots[0].TagCollection.Select(PeakSpotTag.LIPID_RT_CHECK_PASSED, Tool);
            spots[1].TagCollection.Select(PeakSpotTag.LOW_QUALITY_SPECTRUM);
            spots[1].TagCollection.Suppress(PeakSpotTag.CONFIRMED);
            var container = new AlignmentResultContainer { AlignmentSpotProperties = new ObservableCollection<AlignmentSpotProperty>(spots) };
            var file = new AlignmentFileBean { FilePath = Path.Combine(_scratch, "AlignmentResult.arf"), FileName = "AlignmentResult" };

            container.Save(file);
            var loaded = AlignmentResultContainer.Load(file);
            var lazy = AlignmentResultContainer.LoadLazy(file);
            lazy.LoadAlginedPeakPropertiesTask.Wait();

            AssertSameTags(spots.Select(s => s.TagCollection).ToList(), loaded.AlignmentSpotProperties.Select(s => s.TagCollection).ToList());
            AssertSameTags(spots.Select(s => s.TagCollection).ToList(), lazy.AlignmentSpotProperties.Select(s => s.TagCollection).ToList());
            Assert.AreEqual(Tool, loaded.AlignmentSpotProperties[0].TagCollection.GetSource(PeakSpotTag.LIPID_RT_CHECK_PASSED));
            Assert.IsTrue(loaded.AlignmentSpotProperties[1].TagCollection.IsSuppressed(PeakSpotTag.CONFIRMED));
        }

        [TestMethod]
        public void ResultSidecarsResolveCustomDefinitionsAndPreserveProvenance() {
            var registry = new PeakSpotTagRegistry();
            var tag = registry.Create("Needs standard", "S");
            var unused = registry.Create("Second review", "R");
            var peak = Peak(3);
            peak.TagCollection.Select(tag.Tag, Agent);
            var spot = Spot(2);
            spot.TagCollection.SelectByPerson(tag.Tag);
            spot.TagCollection.Suppress(unused.Tag, Agent);
            var analysis = new AnalysisFileBean {
                PeakAreaBeanInformationFilePath = Path.Combine(_scratch, "custom.pai"),
                CurationTags = registry,
            };
            var alignment = new AlignmentFileBean {
                FilePath = Path.Combine(_scratch, "alignment.arf"),
                CurationTags = registry,
            };
            var result = new AlignmentResultContainer {
                AlignmentSpotProperties = new ObservableCollection<AlignmentSpotProperty> { spot },
            };

            analysis.SaveChromatogramPeakFeatures([peak]);
            result.Save(alignment);
            registry.UpdateDisplay(tag.Id, "Standard requested", "Q");
            registry.UpdateDisplay(PeakSpotTag.LIPID_RT_CHECK_PASSED.Id, "RT accepted", "Y");

            foreach (var file in new[] { "custom_tags.xml", "alignment_tags.xml" }) {
                var definitions = XElement.Load(Path.Combine(_scratch, file)).Element("Definitions")!;
                var saved = definitions.Elements("Tag").Single(d => (int)d.Element("Id")! == tag.Id);
                Assert.AreEqual("Needs standard", (string?)saved.Element("Label"));
                Assert.AreEqual("S", (string?)saved.Element("Glyph"));
                Assert.IsTrue(definitions.Elements("Tag").Any(d => (int)d.Element("Id")! == unused.Id));
            }

            var standalonePeak = MsdialPeakSerializer.LoadChromatogramPeakFeatures(analysis.PeakAreaBeanInformationFilePath).Single();
            var standaloneTag = standalonePeak.TagCollection.Selected.Single();
            Assert.AreEqual(tag.Id, standaloneTag.Id);
            Assert.AreEqual("Needs standard", standaloneTag.Label);
            Assert.AreEqual(Agent, standalonePeak.TagCollection.GetSource(tag.Tag));

            var standaloneSpot = AlignmentResultContainer.Load(new AlignmentFileBean { FilePath = alignment.FilePath }).AlignmentSpotProperties.Single();
            Assert.AreEqual("Needs standard", standaloneSpot.TagCollection.Selected.Single().Label);
            Assert.AreEqual(Agent, standaloneSpot.TagCollection.GetSuppressionSource(unused.Tag));

            var projectPeak = analysis.LoadChromatogramPeakFeatureCollectionAsync().GetAwaiter().GetResult().Items.Single();
            var projectResult = AlignmentResultContainer.LoadLazy(alignment);
            // The peak properties file stays open until the background read ends, and the test saves over it below.
            projectResult.LoadAlginedPeakPropertiesTask.Wait();
            var projectSpot = projectResult.AlignmentSpotProperties.Single();
            Assert.AreEqual("Standard requested", projectPeak.TagCollection.Selected.Single().Label);
            Assert.AreEqual("Standard requested", projectSpot.TagCollection.Selected.Single().Label);
            Assert.IsTrue(projectPeak.TagCollection.IsSelected(tag.Tag));
            Assert.IsTrue(projectSpot.TagCollection.IsSelected(tag.Tag));

            analysis.SaveChromatogramPeakFeatures([projectPeak]);
            result.Save(alignment);
            foreach (var file in new[] { "custom_tags.xml", "alignment_tags.xml" }) {
                var resaved = XElement.Load(Path.Combine(_scratch, file)).Element("Definitions")!;
                var saved = resaved.Elements("Tag").Single(d => (int)d.Element("Id")! == tag.Id);
                Assert.AreEqual("Standard requested", (string?)saved.Element("Label"));
                Assert.AreEqual("Q", (string?)saved.Element("Glyph"));
                var rt = resaved.Elements("Tag").Single(d => (int)d.Element("Id")! == PeakSpotTag.LIPID_RT_CHECK_PASSED.Id);
                Assert.AreEqual("RT accepted", (string?)rt.Element("Label"));
                Assert.AreEqual("Y", (string?)rt.Element("Glyph"));
                Assert.AreEqual("Lipid RT check passed", (string?)rt.Element("CanonicalName"));
            }
        }

        [TestMethod]
        public void FullAndLazyAlignmentLoadsMigrateLegacyRtConfirmation() {
            var container = new AlignmentResultContainer {
                AlignmentSpotProperties = new ObservableCollection<AlignmentSpotProperty> { Spot(1), Spot(2) },
            };
            var file = new AlignmentFileBean { FilePath = Path.Combine(_scratch, "LegacyAlignment.arf"), FileName = "LegacyAlignment" };
            container.Save(file);
            XElement.Parse("""
                <PeakSpotTags><Peaks>
                    <Peak Id="1"><Tag Source="MsdialLipidRtCheck/1.1">1</Tag></Peak>
                    <Peak Id="2"><Tag Source="">1</Tag><Suppressed Source="User">2</Suppressed></Peak>
                </Peaks></PeakSpotTags>
                """).Save(Path.Combine(_scratch, "LegacyAlignment_tags.xml"));

            var loaded = AlignmentResultContainer.Load(file);
            var lazy = AlignmentResultContainer.LoadLazy(file);
            lazy.LoadAlginedPeakPropertiesTask.Wait();
            lazy.Save(file);
            var reopened = AlignmentResultContainer.Load(file);

            foreach (var result in new[] { loaded, lazy, reopened }) {
                var auto = result.AlignmentSpotProperties[0].TagCollection;
                Assert.AreEqual("MsdialLipidRtCheck/1.1", auto.GetSource(PeakSpotTag.LIPID_RT_CHECK_PASSED));
                Assert.IsFalse(auto.IsSelected(PeakSpotTag.CONFIRMED));
                var manual = result.AlignmentSpotProperties[1].TagCollection;
                Assert.IsTrue(manual.IsSelected(PeakSpotTag.CONFIRMED));
                Assert.IsNull(manual.GetSource(PeakSpotTag.CONFIRMED));
                Assert.IsFalse(manual.IsSelected(PeakSpotTag.LIPID_RT_CHECK_PASSED));
                Assert.IsTrue(manual.IsSuppressed(PeakSpotTag.LOW_QUALITY_SPECTRUM));
            }
        }

        [TestMethod]
        public void TheFileLooksAsTheAddendumSays() {
            var peaks = new[] { Peak(123) };
            peaks[0].TagCollection.Select(PeakSpotTag.MISANNOTATION);
            peaks[0].TagCollection.Select(PeakSpotTag.LIPID_RT_CHECK_PASSED, Tool);
            var other = Peak(124);
            other.TagCollection.Suppress(PeakSpotTag.CONFIRMED);

            var doc = PeakSpotTagXml.Create(peaks.Append(other), p => p.MasterPeakID, p => p.TagCollection);

            var peak = doc.Descendants("Peak").Single(e => e.Attribute("Id")!.Value == "123");
            Assert.AreEqual("<Tag>3</Tag>", peak.Elements("Tag").ElementAt(0).ToString(SaveOptions.DisableFormatting), "a person's tag is written exactly as before");
            Assert.AreEqual("<Tag Source=\"MsdialLipidRtCheck/1.0\">6</Tag>", peak.Elements("Tag").ElementAt(1).ToString(SaveOptions.DisableFormatting));
            var suppressed = doc.Descendants("Peak").Single(e => e.Attribute("Id")!.Value == "124");
            Assert.AreEqual("<Peak Id=\"124\"><Suppressed Source=\"User\">1</Suppressed></Peak>", suppressed.ToString(SaveOptions.DisableFormatting));
        }

        [TestMethod]
        public void WithoutProvenanceTheFileIsWhatTheOldWriterWrote() {
            var peaks = new[] { Peak(0), Peak(1), Peak(2) };
            peaks[0].TagCollection.Select(PeakSpotTag.CONFIRMED);
            peaks[0].TagCollection.Select(PeakSpotTag.OVERANNOTATION);
            peaks[2].TagCollection.Select(PeakSpotTag.COELUTION);

            var now = PeakSpotTagXml.Create(peaks, p => p.MasterPeakID, p => p.TagCollection);

            Assert.AreEqual(WriteAsBeforeProvenance(peaks).Element("Peaks")!.ToString(), now.Element("Peaks")!.ToString());
        }

        [TestMethod]
        public void AFileWrittenBeforeProvenanceReadsAsTagsWithNoSourceAndNothingSuppressed() {
            var before = new[] { Peak(0), Peak(1) };
            before[0].TagCollection.Select(PeakSpotTag.CONFIRMED);
            before[0].TagCollection.Select(PeakSpotTag.MISANNOTATION);
            var file = Path.Combine(_scratch, "old.pai");
            MsdialPeakSerializer.SaveChromatogramPeakFeatures(file, before.ToList());
            // The tag file as the old writer wrote it.
            WriteAsBeforeProvenance(before).Save(Path.Combine(_scratch, "old_tags.xml"));

            var loaded = MsdialPeakSerializer.LoadChromatogramPeakFeatures(file);

            CollectionAssert.AreEqual(new[] { PeakSpotTag.CONFIRMED, PeakSpotTag.MISANNOTATION }, loaded[0].TagCollection.Selected.ToArray());
            Assert.IsNull(loaded[0].TagCollection.GetSource(PeakSpotTag.CONFIRMED));
            Assert.IsNull(loaded[0].TagCollection.GetSource(PeakSpotTag.MISANNOTATION));
            Assert.AreEqual(0, loaded[0].TagCollection.Suppressed.Count);
            Assert.IsFalse(loaded[1].TagCollection.HasEntries());
        }

        [TestMethod]
        public void TheOldReaderReadsTheOriginalSelectedTagsAndIgnoresTheRtPass() {
            var peaks = new[] { Peak(0), Peak(1), Peak(2), Peak(3) };
            peaks[0].TagCollection.Select(PeakSpotTag.MISANNOTATION);
            peaks[0].TagCollection.Select(PeakSpotTag.LIPID_RT_CHECK_PASSED, Tool);
            peaks[1].TagCollection.Suppress(PeakSpotTag.CONFIRMED);
            peaks[2].TagCollection.Select(PeakSpotTag.CONFIRMED, Agent);
            peaks[2].TagCollection.Select(PeakSpotTag.COELUTION);
            peaks[2].TagCollection.Suppress(PeakSpotTag.OVERANNOTATION);
            var file = Path.Combine(_scratch, "new.pai");
            MsdialPeakSerializer.SaveChromatogramPeakFeatures(file, peaks.ToList());

            var old = ReadAsBeforeProvenance(XElement.Load(Path.Combine(_scratch, "new_tags.xml")));

            foreach (var peak in peaks) {
                var oldTags = old.TryGetValue(peak.MasterPeakID, out var tags) ? tags : Array.Empty<PeakSpotTag>();
                CollectionAssert.AreEqual(peak.TagCollection.Selected.Where(tag => tag.Id <= 5).ToArray(), oldTags, $"peak {peak.MasterPeakID}");
            }
            Assert.AreEqual(0, old[1].Length, "a peak with only a suppression reads as a peak without tags");
        }

        [TestMethod]
        public void AnUnknownTagIdOrAMissingPeakIdIsSkipped() {
            var doc = XElement.Parse(
                "<PeakSpotTags><Peaks>" +
                "<Peak><Tag>1</Tag></Peak>" +
                "<Peak Id=\"5\"><Tag Source=\"x\">99</Tag><Tag>2</Tag><Suppressed>98</Suppressed><Suppressed>1</Suppressed></Peak>" +
                "</Peaks></PeakSpotTags>");
            var peaks = new[] { Peak(5) };

            PeakSpotTagXml.Apply(doc, peaks, p => p.MasterPeakID, p => p.TagCollection);

            CollectionAssert.AreEqual(new[] { PeakSpotTag.LOW_QUALITY_SPECTRUM }, peaks[0].TagCollection.Selected.ToArray());
            CollectionAssert.AreEqual(new[] { PeakSpotTag.CONFIRMED }, peaks[0].TagCollection.Suppressed.ToArray());
            Assert.IsNull(peaks[0].TagCollection.GetSuppressionSource(PeakSpotTag.CONFIRMED), "no Source attribute, no source");
        }

        private static void AssertSameTags(IReadOnlyList<PeakSpotTagCollection> expected, IReadOnlyList<PeakSpotTagCollection> actual) {
            Assert.AreEqual(expected.Count, actual.Count);
            for (var i = 0; i < expected.Count; i++) {
                CollectionAssert.AreEqual(expected[i].Selected.ToArray(), actual[i].Selected.ToArray(), $"selected, object {i}");
                CollectionAssert.AreEqual(expected[i].Selected.Select(expected[i].GetSource).ToArray(), actual[i].Selected.Select(actual[i].GetSource).ToArray(), $"sources, object {i}");
                CollectionAssert.AreEqual(expected[i].Suppressed.ToArray(), actual[i].Suppressed.ToArray(), $"suppressed, object {i}");
                CollectionAssert.AreEqual(expected[i].Suppressed.Select(expected[i].GetSuppressionSource).ToArray(), actual[i].Suppressed.Select(actual[i].GetSuppressionSource).ToArray(), $"suppression sources, object {i}");
            }
        }

        private static ChromatogramPeakFeature Peak(int id) {
            return new ChromatogramPeakFeature(new BaseChromatogramPeakFeature
            {
                Mass = 500d + id, PeakHeightTop = 1e5, ChromXsLeft = new ChromXs(1d), ChromXsTop = new ChromXs(1d + id), ChromXsRight = new ChromXs(2d + id),
            })
            {
                MasterPeakID = id,
            };
        }

        private static AlignmentSpotProperty Spot(int id) {
            return new AlignmentSpotProperty
            {
                MasterAlignmentID = id,
                AlignmentID = id,
                TimesCenter = new ChromXs(1d + id),
                MassCenter = 500d + id,
                AlignedPeakProperties = new List<AlignmentChromPeakFeature>(),
                AlignmentDriftSpotFeatures = new List<AlignmentSpotProperty>(),
            };
        }

        // ---- the old logic, verbatim from master 1cb207a44 ----

        private static XElement WriteAsBeforeProvenance(IEnumerable<ChromatogramPeakFeature> chromPeakFeatures) {
            var defsElement = new XElement("Definitions");
            foreach (var tag in PeakSpotTag.AllTypes().Where(tag => tag.Id <= 5)) {
                var tagElement = new XElement("Tag", new XElement("Id", tag.Id), new XElement("Label", tag.Label));
                defsElement.Add(tagElement);
            }
            var peaksElement = new XElement("Peaks");
            foreach (var peak in chromPeakFeatures) {
                if (!peak.TagCollection.Any()) {
                    continue;
                }
                var peakElement = new XElement("Peak");
                peakElement.SetAttributeValue("Id", peak.MasterPeakID);
                foreach (var tag in peak.TagCollection.Selected) {
                    peakElement.Add(new XElement("Tag", tag.Id));
                }
                peaksElement.Add(peakElement);
            }
            return new XElement("PeakSpotTags", defsElement, peaksElement);
        }

        private static Dictionary<int, PeakSpotTag[]> ReadAsBeforeProvenance(XElement doc) {
            var dic = new Dictionary<int, PeakSpotTag[]>();
            foreach (var peakElement in doc.Descendants("Peak")) {
                if (int.TryParse(peakElement.Attribute("Id").Value, out var id)) {
                    var tags = peakElement.Elements("Tag")
                        .Select(elem => int.TryParse(elem.Value, out var v) && v <= 5 ? PeakSpotTag.GetById(v) : null)
                        .Where(v => v != null)
                        .ToArray();
                    dic[id] = tags;
                }
            }
            return dic;
        }
    }
}
