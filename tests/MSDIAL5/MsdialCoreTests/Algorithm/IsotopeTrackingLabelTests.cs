using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.FormulaGenerator.DataObj;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm.Tests
{
    [TestClass()]
    public class IsotopeTrackingLabelTests
    {
        private const double GlucoseMz = 181.0707; // C6H12O6 [M+H]+

        [TestMethod()]
        public void EveryFormWithOneToSixO18LabelsIsAssignedToTheUnlabeledOneAtTheDefaultTolerance() {
            var result = Track(3, MassDiffDictionary.O18_O16, 6);

            AssertAllAssigned(result);
        }

        // The largest number of labels is looked up by the name of the label.
        [TestMethod()]
        public void TheFormsOfACarbonNitrogenAndSulfurLabelAreAssignedToTheUnlabeledOne() {
            var result = Track(7, MassDiffDictionary.C13_C12 + MassDiffDictionary.N15_N14 + MassDiffDictionary.S34_S32, 3);

            AssertAllAssigned(result);
        }

        /// <summary>One unidentified compound as a row without label (ID 0) and one row for each number of labels.</summary>
        private static List<AlignmentSpotProperty> Track(int selectedLabel, double massDifference, int labels) {
            var parameter = new ParameterBase { TrackingIsotopeLabels = true, NonLabeledReferenceID = 0, };
            parameter.IsotopeTrackingDictionary.SelectedID = selectedLabel;
            var container = new AlignmentResultContainer
            {
                AlignmentSpotProperties = new ObservableCollection<AlignmentSpotProperty>(Enumerable.Range(0, labels + 1).Select(i => Spot(i, GlucoseMz + i * massDifference))),
            };

            IsotopeTracking.SetIsotopeTrackingID(container, parameter, new List<MoleculeMsReference>(), null);

            return container.AlignmentSpotProperties.ToList();
        }

        private static AlignmentSpotProperty Spot(int id, double mz) {
            return new AlignmentSpotProperty
            {
                AlignmentID = id,
                MasterAlignmentID = id,
                RepresentativeFileID = 0,
                MassCenter = mz,
                TimesCenter = new ChromXs(5d, ChromXType.RT, ChromXUnit.Min),
                AlignedPeakProperties = new List<AlignmentChromPeakFeature>
                {
                    new AlignmentChromPeakFeature { FileID = 0, PeakID = id, MasterPeakID = id, PeakHeightTop = 1e5, },
                },
            };
        }

        private static void AssertAllAssigned(List<AlignmentSpotProperty> spots) {
            CollectionAssert.AreEqual(new int[spots.Count], spots.Select(spot => spot.PeakCharacter.IsotopeParentPeakID).ToArray(),
                "parent IDs: " + string.Join(", ", spots.Select(spot => spot.PeakCharacter.IsotopeParentPeakID)));
            CollectionAssert.AreEqual(Enumerable.Range(0, spots.Count).ToArray(), spots.Select(spot => spot.PeakCharacter.IsotopeWeightNumber).ToArray(),
                "numbers of labels: " + string.Join(", ", spots.Select(spot => spot.PeakCharacter.IsotopeWeightNumber)));
        }
    }
}
