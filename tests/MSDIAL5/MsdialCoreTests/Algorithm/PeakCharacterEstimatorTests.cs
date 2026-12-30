using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.MSDec;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CompMs.MsdialCore.Algorithm.Tests;

[TestClass()]
public class PeakCharacterEstimatorTests
{
    [TestMethod()]
    public void CharacterAssignerBasedInChIKeysTest() {
        var peaks = new List<ChromatogramPeakFeature>
        {
            new ChromatogramPeakFeature
            {
                MasterPeakID = 1, PeakID = 1,
                ChromXs = new ChromXs(1, ChromXType.RT, ChromXUnit.Min),
                InChIKey = "HFGSQOYIOKBQOW-UHFFFAOYNA-N",
                PeakCharacter = new IonFeatureCharacter { IsotopeWeightNumber = 0, },
            },
            new ChromatogramPeakFeature // success 1
            {
                MasterPeakID = 2, PeakID = 2,
                ChromXs = new ChromXs(1, ChromXType.RT, ChromXUnit.Min),
                InChIKey = "HFGSQOYIOKBQOW-UHFFFAOYNA-N",
                PeakCharacter = new IonFeatureCharacter { IsotopeWeightNumber = 0, }
            },
            new ChromatogramPeakFeature // success 2
            {
                MasterPeakID = 3, PeakID = 3,
                ChromXs = new ChromXs(1, ChromXType.RT, ChromXUnit.Min),
                InChIKey = "HFGSQOYIOKBQOW-UHFFFAOYNA-N",
                PeakCharacter = new IonFeatureCharacter { IsotopeWeightNumber = 0, }
            },
            new ChromatogramPeakFeature // IsotopeWeigthNumber >= 1
            {
                MasterPeakID = 4, PeakID = 4,
                ChromXs = new ChromXs(1, ChromXType.RT, ChromXUnit.Min),
                InChIKey = "HFGSQOYIOKBQOW-UHFFFAOYNA-N",
                PeakCharacter = new IonFeatureCharacter { IsotopeWeightNumber = 1, }
            },
            new ChromatogramPeakFeature // Not Ref.Matched
            {
                MasterPeakID = 5, PeakID = 5,
                ChromXs = new ChromXs(1, ChromXType.RT, ChromXUnit.Min),
                InChIKey = "HFGSQOYIOKBQOW-UHFFFAOYNA-N",
                PeakCharacter = new IonFeatureCharacter { IsotopeWeightNumber = 0, }
            },
            new ChromatogramPeakFeature // invalid InChIKey
            {
                MasterPeakID = 6, PeakID = 6,
                ChromXs = new ChromXs(1, ChromXType.RT, ChromXUnit.Min),
                InChIKey = "HFGSQOYIOKBQOW-UHFFFAOYNA",
                PeakCharacter = new IonFeatureCharacter { IsotopeWeightNumber = 0, }
            },
        };
        peaks[0].MatchResults.AddResult(new MsScanMatchResult { AnnotatorID = "matched", Source = SourceType.MspDB, Priority = 1, });
        peaks[1].MatchResults.AddResult(new MsScanMatchResult { AnnotatorID = "matched", Source = SourceType.MspDB, Priority = 1, });
        peaks[2].MatchResults.AddResult(new MsScanMatchResult { AnnotatorID = "matched", Source = SourceType.MspDB, Priority = 1, });
        peaks[3].MatchResults.AddResult(new MsScanMatchResult { AnnotatorID = "matched", Source = SourceType.MspDB, Priority = 1, });
        peaks[4].MatchResults.AddResult(new MsScanMatchResult { AnnotatorID = "suggested", Source = SourceType.MspDB, Priority = 1, });
        peaks[5].MatchResults.AddResult(new MsScanMatchResult { AnnotatorID = "matched", Source = SourceType.MspDB, Priority = 1, });
        var stubProvider = new FakeProvider();
        var stubDecs = new List<MSDecResult>();
        var evaluator = new FakeEvaluator(matched: "matched", suggested: "suggested");
        var stubParameter = new ParameterBase();
        var stubFile = new AnalysisFileBean();

        new PeakCharacterEstimator(0, 100).CharacterAssigner(peaks, stubDecs, evaluator, stubParameter, new RawSpectra(stubProvider, stubParameter.IonMode, stubFile.AcquisitionType));

        Assert.IsTrue(peaks[0].PeakCharacter.IsLinked);
        Assert.AreEqual(1, peaks[0].PeakCharacter.AdductParent);
        Assert.IsTrue(peaks[0].PeakCharacter.PeakLinks.Any(link => link.Character == PeakLinkFeatureEnum.Adduct && link.LinkedPeakID == 2));
        Assert.IsTrue(peaks[0].PeakCharacter.PeakLinks.Any(link => link.Character == PeakLinkFeatureEnum.Adduct && link.LinkedPeakID == 3));
        Assert.IsTrue(peaks[1].PeakCharacter.IsLinked);
        Assert.AreEqual(1, peaks[1].PeakCharacter.AdductParent);
        Assert.IsTrue(peaks[1].PeakCharacter.PeakLinks.Any(link => link.Character == PeakLinkFeatureEnum.Adduct && link.LinkedPeakID == 1));
        Assert.IsTrue(peaks[2].PeakCharacter.IsLinked);
        Assert.AreEqual(1, peaks[2].PeakCharacter.AdductParent);
        Assert.IsTrue(peaks[2].PeakCharacter.PeakLinks.Any(link => link.Character == PeakLinkFeatureEnum.Adduct && link.LinkedPeakID == 1));
        Assert.IsFalse(peaks[3].PeakCharacter.IsLinked);
        Assert.IsFalse(peaks[4].PeakCharacter.IsLinked);
        Assert.IsFalse(peaks[5].PeakCharacter.IsLinked);
    }

    [DataTestMethod()]
    [DataRow(0.0177f)] [DataRow(0.01f)] [DataRow(0f)] [DataRow(1000f)]
    public void CoelutingPeaksAreThoseThatACheckOfEveryPeakFinds(float margin) {
        var random = new Random(3);
        // Scan times repeat, and a peak without one is at 0.
        var positions = Enumerable.Range(0, 400).Select(i => i % 50 == 0 ? 0 : Math.Round(random.NextDouble() * 60) * 0.00885).ToArray();
        positions[7] = double.NaN;
        positions[8] = positions[9] + margin;
        var search = new PeakCharacterEstimator.CoelutingPeakSearch(positions);
        for (int i = 0; i < positions.Length; i++) {
            foreach (var start in new[] { 0, i / 2, i, positions.Length }) {
                var expected = Enumerable.Range(0, positions.Length).Where(j => j >= start && Math.Abs(positions[j] - positions[i]) <= margin).ToArray();
                CollectionAssert.AreEqual(expected, search.Find(i, start, margin));
            }
        }
    }

    [DataTestMethod()]
    [DataRow(50d)] [DataRow(5d)] [DataRow(5000d)]
    public void PeaksNearAnMzAreThoseThatACheckOfEveryPeakFinds(double ppm) {
        var random = new Random(4);
        var peaks = Enumerable.Range(0, 600).Select(i => new ChromatogramPeakFeature(new BaseChromatogramPeakFeature { Mass = Math.Round(100 + random.NextDouble() * 20, 3), }) { PeakID = i, }).ToArray();
        var search = new PeakCharacterEstimator.PeakMassSearch(peaks);
        for (int n = 0; n < 300; n++) {
            var precursors = Enumerable.Range(0, n % 4).Select(_ => new SearchedPrecursor { PrecursorMz = 99 + random.NextDouble() * 22, }).ToList();
            if (n % 10 == 9) {
                precursors.Add(new SearchedPrecursor { PrecursorMz = precursors[0].PrecursorMz, });
                precursors.Add(new SearchedPrecursor { PrecursorMz = -5, });
                precursors.Add(new SearchedPrecursor { PrecursorMz = double.NaN, });
            }
            bool IsNear(ChromatogramPeakFeature peak) => precursors.Any(p => Math.Abs(peak.PeakFeature.Mass - p.PrecursorMz) < peak.PeakFeature.Mass * ppm / 1000000.0);
            var near = search.FindNear(precursors, ppm).ToArray();
            CollectionAssert.AreEqual(peaks.Where(IsNear).ToArray(), near.Where(IsNear).ToArray());
            CollectionAssert.AreEqual(near.OrderBy(p => p.PeakID).Distinct().ToArray(), near);
            Assert.IsTrue(near.Length <= near.Count(IsNear) + 1, "Only a peak at the very edge can be too much.");
        }
    }

    [TestMethod()]
    public void ResetAdductAndLinkTest() {
        var estimator = new PeakCharacterEstimator(0d, 100d);
        var hadduct = AdductIon.GetAdductIon("[M+H]+");
        var nh4adduct = AdductIon.GetAdductIon("[M+NH4]+");
        var peaks = new[]
        {
            new ChromatogramPeakFeature {
                MasterPeakID = 0, PeakID = 0, PeakFeature = new BaseChromatogramPeakFeature { Mass = 50d, }, AdductType = hadduct,
                PeakCharacter = new IonFeatureCharacter { AdductType = hadduct, IsotopeWeightNumber = 0, IsotopeParentPeakID = 0, IsLinked = false, PeakLinks = [], } },
            new ChromatogramPeakFeature {
                MasterPeakID = 1, PeakID = 1, PeakFeature = new BaseChromatogramPeakFeature { Mass = 100d, }, AdductType = hadduct,
                PeakCharacter = new IonFeatureCharacter { AdductType = hadduct, IsotopeWeightNumber = 0, IsotopeParentPeakID = 1, IsLinked = false, PeakLinks = [], } },
            new ChromatogramPeakFeature {
                MasterPeakID = 2, PeakID = 2, PeakFeature = new BaseChromatogramPeakFeature { Mass = 101d, }, AdductType = hadduct,
                PeakCharacter = new IonFeatureCharacter { AdductType = hadduct, IsotopeWeightNumber = 1, IsotopeParentPeakID = 1, IsLinked = false, PeakLinks = [], } },
            new ChromatogramPeakFeature {
                MasterPeakID = 3, PeakID = 3, PeakFeature = new BaseChromatogramPeakFeature { Mass = 102d, }, AdductType = nh4adduct,
                PeakCharacter = new IonFeatureCharacter { AdductType = nh4adduct, IsotopeWeightNumber = 2, IsotopeParentPeakID = 1, IsLinked = false, PeakLinks = [], } },
            new ChromatogramPeakFeature {
                MasterPeakID = 4, PeakID = 4, PeakFeature = new BaseChromatogramPeakFeature { Mass = 103d, }, AdductType = hadduct,
                PeakCharacter = new IonFeatureCharacter { AdductType = hadduct, IsotopeWeightNumber = 3, IsotopeParentPeakID = 1, IsLinked = false, PeakLinks = [], } },
            new ChromatogramPeakFeature {
                MasterPeakID = 5, PeakID = 5, PeakFeature = new BaseChromatogramPeakFeature { Mass = 104d, }, AdductType = hadduct,
                PeakCharacter = new IonFeatureCharacter { AdductType = hadduct, IsotopeWeightNumber = 4, IsotopeParentPeakID = 1, IsLinked = false, PeakLinks = [], } },
        };
        peaks[3].MatchResults.AddResult(new MsScanMatchResult() { IsReferenceMatched = true });

        var evaluator = new MsScanMatchResultEvaluator(new Common.Parameter.MsRefSearchParameterBase());
        estimator.ResetAdductAndLink(peaks, evaluator);

        var expects = new[]
        {
            new ChromatogramPeakFeature {
                MasterPeakID = 0, PeakID = 0, PeakFeature = new BaseChromatogramPeakFeature { Mass = 50d, }, AdductType = hadduct,
                PeakCharacter = new IonFeatureCharacter { AdductType = hadduct, IsotopeWeightNumber = 0, IsotopeParentPeakID = 0, IsLinked = false, PeakLinks = [], } },
            new ChromatogramPeakFeature {
                MasterPeakID = 1, PeakID = 1, PeakFeature = new BaseChromatogramPeakFeature { Mass = 100d, }, AdductType = hadduct,
                PeakCharacter = new IonFeatureCharacter { AdductType = hadduct, IsotopeWeightNumber = 0, IsotopeParentPeakID = 1, IsLinked = true, PeakLinks = [ new() { LinkedPeakID = 2, Character = PeakLinkFeatureEnum.Isotope, }, new() { LinkedPeakID = 4, Character = PeakLinkFeatureEnum.Isotope, }, new() { LinkedPeakID = 5, Character = PeakLinkFeatureEnum.Isotope, }, ], } },
            new ChromatogramPeakFeature {
                MasterPeakID = 2, PeakID = 2, PeakFeature = new BaseChromatogramPeakFeature { Mass = 101d, }, AdductType = hadduct,
                PeakCharacter = new IonFeatureCharacter { AdductType = hadduct, IsotopeWeightNumber = 1, IsotopeParentPeakID = 1, IsLinked = true, PeakLinks = [ new() { LinkedPeakID = 1, Character = PeakLinkFeatureEnum.Isotope, }, ], } },
            new ChromatogramPeakFeature {
                MasterPeakID = 3, PeakID = 3, PeakFeature = new BaseChromatogramPeakFeature { Mass = 102d, }, AdductType = nh4adduct,
                PeakCharacter = new IonFeatureCharacter { AdductType = nh4adduct, IsotopeWeightNumber = 0, IsotopeParentPeakID = 3, IsLinked = false, PeakLinks = [], } },
            new ChromatogramPeakFeature {
                MasterPeakID = 4, PeakID = 4, PeakFeature = new BaseChromatogramPeakFeature { Mass = 103d, }, AdductType = hadduct,
                PeakCharacter = new IonFeatureCharacter { AdductType = hadduct, IsotopeWeightNumber = 3, IsotopeParentPeakID = 1, IsLinked = true, PeakLinks = [ new() { LinkedPeakID = 1, Character = PeakLinkFeatureEnum.Isotope, } ], } },
            new ChromatogramPeakFeature {
                MasterPeakID = 5, PeakID = 5, PeakFeature = new BaseChromatogramPeakFeature { Mass = 104d, }, AdductType = hadduct,
                PeakCharacter = new IonFeatureCharacter { AdductType = hadduct, IsotopeWeightNumber = 4, IsotopeParentPeakID = 1, IsLinked = true, PeakLinks = [ new() { LinkedPeakID = 1, Character = PeakLinkFeatureEnum.Isotope, } ], } },
        };

        Assert.AreEqual(expects.Length, peaks.Length);
        for (int i = 0; i < expects.Length; i++) {
            Assert.AreEqual(expects[i].PeakCharacter.IsotopeParentPeakID, peaks[i].PeakCharacter.IsotopeParentPeakID);
            Assert.AreEqual(expects[i].PeakCharacter.IsotopeWeightNumber, peaks[i].PeakCharacter.IsotopeWeightNumber);
            Assert.AreEqual(expects[i].PeakCharacter.AdductType, peaks[i].PeakCharacter.AdductType);
            Assert.AreEqual(expects[i].PeakCharacter.IsLinked, peaks[i].PeakCharacter.IsLinked);
            Assert.AreEqual(expects[i].PeakCharacter.PeakLinks.Count, peaks[i].PeakCharacter.PeakLinks.Count);
            CollectionAssert.AreEquivalent(expects[i].PeakCharacter.PeakLinks.Select(l => l.LinkedPeakID).ToArray(), peaks[i].PeakCharacter.PeakLinks.Select(l => l.LinkedPeakID).ToArray());
            CollectionAssert.AreEquivalent(expects[i].PeakCharacter.PeakLinks.Select(l => l.Character).ToArray(), peaks[i].PeakCharacter.PeakLinks.Select(l => l.Character).ToArray());
        }
    }

    [TestMethod()]
    public void ProcessAfterClearingMatchResultsDoesNotKeepAdductOfEarlierAnnotation() {
        // An earlier run suggested "Cer_d7 20:2;O2 [M+HCOO]-" and the estimator linked the peak to another one.
        // Re-running from identification gives the peak no annotation, and only [M-H]- is searched.
        var formate = AdductIon.GetAdductIon("[M+HCOO]-");
        var peaks = new List<ChromatogramPeakFeature>
        {
            new ChromatogramPeakFeature {
                MasterPeakID = 0, PeakID = 0, Name = "low score: Cer_d7 20:2;O2",
                ChromXs = new ChromXs(5d, ChromXType.RT, ChromXUnit.Min),
                PeakFeature = new BaseChromatogramPeakFeature { Mass = 600d, },
                PeakCharacter = new IonFeatureCharacter {
                    IsotopeWeightNumber = 0, IsotopeParentPeakID = 0, Charge = 1,
                    AdductParent = 0, PeakGroupID = 0, IsLinked = true,
                    PeakLinks = [ new() { LinkedPeakID = 1, Character = PeakLinkFeatureEnum.Adduct, }, ],
                },
            },
            new ChromatogramPeakFeature {
                MasterPeakID = 1, PeakID = 1,
                ChromXs = new ChromXs(8d, ChromXType.RT, ChromXUnit.Min),
                PeakFeature = new BaseChromatogramPeakFeature { Mass = 300d, },
                PeakCharacter = new IonFeatureCharacter {
                    IsotopeWeightNumber = 0, IsotopeParentPeakID = 1, Charge = 1,
                    AdductParent = 0, PeakGroupID = 0, IsLinked = true,
                    PeakLinks = [ new() { LinkedPeakID = 0, Character = PeakLinkFeatureEnum.Adduct, }, ],
                },
            },
        };
        peaks[0].SetAdductType(formate);
        peaks[0].MatchResults.AddResult(new MsScanMatchResult { AnnotatorID = "suggested", Name = "Cer_d7 20:2;O2", Source = SourceType.MspDB, Priority = 1, });
        Assert.IsTrue(peaks[0].IsAdductTypeFormatted);
        var collection = new ChromatogramPeakFeatureCollection(peaks);
        var parameter = new ParameterBase { IonMode = IonMode.Negative, };
        var evaluator = new FakeEvaluator(matched: "matched", suggested: "suggested");

        collection.ClearMatchResultProperties();
        new PeakCharacterEstimator(0d, 100d).Process(new AnalysisFileBean(), new FakeProvider(), collection.Items, new List<MSDecResult>(), evaluator, parameter, null);

        var deprotonated = AdductIon.GetAdductIon("[M-H]-");
        foreach (var peak in peaks) {
            Assert.AreEqual(deprotonated, peak.AdductType);
            Assert.AreEqual(deprotonated, peak.PeakCharacter.AdductType);
            Assert.AreEqual(1, peak.PeakCharacter.Charge);
            Assert.AreEqual(peak.PeakID, peak.PeakCharacter.AdductParent);
            Assert.AreEqual(0, peak.PeakCharacter.PeakLinks.Count);
            Assert.IsFalse(peak.PeakCharacter.IsLinked);
        }
        Assert.AreNotEqual(peaks[0].PeakCharacter.PeakGroupID, peaks[1].PeakCharacter.PeakGroupID);
    }

    class FakeProvider : IDataProvider
    {
        public ReadOnlyCollection<RawSpectrum> LoadMs1Spectrums() {
            throw new NotImplementedException();
        }

        public Task<ReadOnlyCollection<RawSpectrum>> LoadMs1SpectrumsAsync(CancellationToken token) {
            throw new NotImplementedException();
        }

        public ReadOnlyCollection<RawSpectrum> LoadMsNSpectrums(int level) {
            throw new NotImplementedException();
        }

        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsNSpectrumsAsync(int level, CancellationToken token) {
            throw new NotImplementedException();
        }

        public ReadOnlyCollection<RawSpectrum> LoadMsSpectrums() {
            return new List<RawSpectrum>().AsReadOnly();
        }

        public Task<ReadOnlyCollection<RawSpectrum>> LoadMsSpectrumsAsync(CancellationToken token) {
            throw new NotImplementedException();
        }
    }

    class FakeEvaluator : IMatchResultEvaluator<MsScanMatchResult>
    {
        private readonly string _matched;
        private readonly string _suggested;

        public FakeEvaluator(string matched = null, string suggested = null) {
            _matched = matched;
            _suggested = suggested;
        }

        public List<MsScanMatchResult> FilterByThreshold(IEnumerable<MsScanMatchResult> results) {
            throw new NotImplementedException();
        }

        public bool IsAnnotationSuggested(MsScanMatchResult result) {
            return result.AnnotatorID == _suggested;
        }

        public bool IsReferenceMatched(MsScanMatchResult result) {
            return result.AnnotatorID == _matched;
        }

        public List<MsScanMatchResult> SelectReferenceMatchResults(IEnumerable<MsScanMatchResult> results) {
            throw new NotImplementedException();
        }

        public MsScanMatchResult SelectTopHit(IEnumerable<MsScanMatchResult> results) {
            throw new NotImplementedException();
        }
    }
}