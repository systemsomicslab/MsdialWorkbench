using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.Enum;
using CompMs.Common.Lipidomics;
using CompMs.Common.MessagePack;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;

namespace CompMs.MsdialCore.DataObj.Tests
{
    [TestClass]
    public class EadLipidDictionaryDatabaseTests
    {
        [DataTestMethod]
        [DataRow("PC_d5 18:0_16:1", "PC[D5] 34:1|PC[D5] 16:1_18:0")]
        [DataRow("PC[D5] 34:1|PC[D5] 16:1_18:0", "PC_d5 18:0_16:1")]
        [DataRow("HexCer 18:1;O2/24:0", "Hex-Cer 42:1;O2|Hex-Cer 18:1;O2/24:0")]
        public void ReloadedReferencesKeepTheirIdentityAcrossNames(string stored, string requested) {
            var adduct = AdductIon.GetAdductIon("[M+H]+");
            var reference = new MoleculeMsReference { Name = stored, AdductType = adduct, ScanID = 0 };
            using var stream = new MemoryStream();
            MessagePackDefaultHandler.SaveLargeListToStream(new List<MoleculeMsReference> { reference }, stream);
            stream.Position = 0;
            using var db = new EadLipidDictionaryDatabase("test", Common.DataObj.Result.DataBaseSource.EieioLipid);
            ((IReferenceDataBase)db).Load(stream, string.Empty);
            var lipid = FacadeLipidParser.Default.Parse(requested);
            Assert.IsNotNull(lipid);
            var matches = db.Generates(new[] { lipid }, lipid, adduct, reference);
            Assert.AreEqual(1, matches.Count);
            Assert.AreEqual(stored, matches[0].Name);
            Assert.AreEqual(0, matches[0].ScanID);
        }

        [TestMethod]
        [DataTestMethod]
        [DynamicData(nameof(GetGeneratesDifferentAdductTests), DynamicDataSourceType.Method)]
        public void GeneratesDifferentAdductTests(ILipid lipid1, AdductIon adduct1, ILipid lipid2, AdductIon adduct2, ILipid seed) {
            var db = new EadLipidDictionaryDatabase("stubId", Common.DataObj.Result.DataBaseSource.EieioLipid);
            var stubReference1 = new MoleculeMsReference { AdductType = adduct1, };
            var lipids1 = db.Generates(new[] { lipid1, }, seed, adduct1, stubReference1);
            var stubReference2 = new MoleculeMsReference { AdductType = adduct2, };
            var lipids2 = db.Generates(new[] { lipid2, }, seed, adduct2, stubReference2);
            Assert.AreEqual(1, lipids2.Count);
            Assert.AreEqual(lipid2.Name, lipids2[0].Name);
            Assert.AreEqual(adduct2.ToString(), lipids2[0].AdductType.ToString());
        }

        public static IEnumerable<object[]> GetGeneratesDifferentAdductTests() {
            var pc = new Lipid(LbmClass.PC, 100d, new TotalChain(2, 0, 0, 2, 0, 0));
            yield return new object[] { pc, AdductIon.GetAdductIon("[M+H]+"), pc, AdductIon.GetAdductIon("[M+H]+"), pc };
            var pc2 = new Lipid(LbmClass.PC, 100d, new MolecularSpeciesLevelChains(new AcylChain(1, new DoubleBond(0), new Oxidized(0)), new AcylChain(1, new DoubleBond(0), new Oxidized(0))));
            yield return new object[] { pc, AdductIon.GetAdductIon("[M+H]+"), pc2, AdductIon.GetAdductIon("[M+Na]+"), pc };
            yield return new object[] { pc, AdductIon.GetAdductIon("[M+H]+"), pc, AdductIon.GetAdductIon("[M+Na]+"), pc };
            yield return new object[] { pc, AdductIon.GetAdductIon("[M+Na]+"), pc, AdductIon.GetAdductIon("[M+H]+"), pc };
        }
    }
}
