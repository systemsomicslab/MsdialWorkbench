using CompMs.Common.FormulaGenerator.DataObj;
using CompMs.Common.MessagePack;
using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CompMs.MsdialCore.Parameter.Tests
{
    [TestClass()]
    public class IsotopeTrackingDictionaryTests
    {
        // The setting is stored in projects and method files as the index in this list.
        private static readonly string[] Labels = { "13C", "15N", "34S", "18O", "13C+15N", "13C+34S", "15N+34S", "13C+15N+34S", "Deuterium", };

        private static readonly Dictionary<string, double> MassDifferences = new Dictionary<string, double>
        {
            { "13C", MassDiffDictionary.C13_C12 },
            { "15N", MassDiffDictionary.N15_N14 },
            { "34S", MassDiffDictionary.S34_S32 },
            { "18O", MassDiffDictionary.O18_O16 },
            { "Deuterium", MassDiffDictionary.H2_H1 },
        };

        [TestMethod()]
        public void EveryLabelHasTheMassDifferenceOfTheIsotopesInItsName() {
            var elements = new IsotopeTrackingDictionary().IsotopeElements;

            CollectionAssert.AreEqual(Labels, elements.Select(element => element.ElementName).ToArray());
            AssertMassDifferences(elements);
        }

        [TestMethod()]
        [DeploymentItem(@"Resources\Export\Dataset_2025_07_31_12_31_11.mddata", @"Resources\Export")]
        public void AProjectSavedWithTheOldListIsReadWithTheCorrectedOne() {
            var bytes = File.ReadAllBytes(Path.Combine("Resources", "Export", "Dataset_2025_07_31_12_31_11.mddata"));

            var storage = LZ4MessagePackSerializer.Deserialize<MsdialDataStorage>(bytes);

            var elements = storage.ParameterBase.IsotopeTrackingDictionary.IsotopeElements;
            CollectionAssert.AreEqual(Labels, elements.Select(element => element.ElementName).ToArray());
            AssertMassDifferences(elements);
        }

        [TestMethod()]
        public void ReadingTheOldListKeepsTheSelectionAndTheOtherEntries() {
            var old = new IsotopeTrackingDictionary
            {
                IsotopeElements = new List<IsotopeElement>
                {
                    new IsotopeElement { ElementName = "18O", MassDifference = 1.9979535F },
                    new IsotopeElement { ElementName = "13C+15S+34S", MassDifference = 3.996185631F },
                    new IsotopeElement { ElementName = "18O", MassDifference = 2.004F },
                    new IsotopeElement { ElementName = "81Br", MassDifference = 1.9979535F },
                },
                SelectedID = 1,
            };

            using var stream = new MemoryStream();
            MessagePackDefaultHandler.SaveToStream(old, stream);
            stream.Position = 0;
            var read = MessagePackDefaultHandler.LoadFromStream<IsotopeTrackingDictionary>(stream);

            Assert.AreEqual(1, read.SelectedID);
            CollectionAssert.AreEqual(new[] { "18O", "13C+15N+34S", "18O", "81Br", }, read.IsotopeElements.Select(element => element.ElementName).ToArray());
            CollectionAssert.AreEqual(new[] { 2.00424638F, 3.996185631F, 2.004F, 1.9979535F, }, read.IsotopeElements.Select(element => element.MassDifference).ToArray());
        }

        private static void AssertMassDifferences(IEnumerable<IsotopeElement> elements) {
            foreach (var element in elements) {
                Assert.AreEqual(element.ElementName.Split('+').Sum(isotope => MassDifferences[isotope]), element.MassDifference, 1e-6, element.ElementName);
            }
        }
    }
}
