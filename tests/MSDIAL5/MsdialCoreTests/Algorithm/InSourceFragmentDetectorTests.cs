using CompMs.Common.Components;
using CompMs.Common.DataObj;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using MessagePack;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm.Tests;

[TestClass]
public class InSourceFragmentDetectorTests
{
    private const InSourceFragmentEvidence Likely = InSourceFragmentEvidence.Likely;
    private const InSourceFragmentEvidence Unlikely = InSourceFragmentEvidence.Unlikely;
    private const InSourceFragmentEvidence MolecularIon = InSourceFragmentEvidence.MolecularIon;

    // Likely in-source fragments.

    [TestMethod]
    [DataRow(IonMode.Positive, 148.0604, 130.0499, DisplayName = "[M+H-H2O]+ of glutamic acid")]
    [DataRow(IonMode.Positive, 147.1128, 130.0863, DisplayName = "[M+H-NH3]+ of lysine")]
    [DataRow(IonMode.Positive, 147.1128, 84.0808, DisplayName = "loss of NH3 and HCOOH from lysine")]
    [DataRow(IonMode.Positive, 718.5381, 577.5190, DisplayName = "loss of the head group of PE 34:1")]
    [DataRow(IonMode.Positive, 876.8015, 577.5190, DisplayName = "loss of an acyl chain and NH3 from TG 52:2")]
    [DataRow(IonMode.Negative, 818.5917, 744.5549, DisplayName = "[M-CH3]- of PC 34:1 from the acetate adduct")]
    [DataRow(IonMode.Negative, 716.5236, 255.2330, DisplayName = "acyl chain of PE 34:1")]
    public void NeutralLossOfCoelutingParentIsLikely(IonMode ionMode, double parentMz, double fragmentMz) {
        var file = new TestFile(ionMode);
        var parent = file.Add(parentMz, 1e6, (parentMz, 50), (fragmentMz, 100));
        var fragment = file.Add(fragmentMz, 5e4);
        Assert.AreEqual(Likely, file.Judge(fragment, parent));
    }

    [TestMethod]
    public void FragmentOfDoublyChargedParentIsLikely() {
        var file = new TestFile();
        var parent = file.Add(278.6419, 1e6, (278.6419, 50), (269.6366, 100), (221.0921, 60));
        file.AddIsotopes(parent, 2, 0.31);
        var waterLoss = file.Add(269.6366, 5e4);
        file.AddIsotopes(waterLoss, 2, 0.31);
        var singlyCharged = file.Add(221.0921, 5e4);
        file.AddIsotopes(singlyCharged, 1, 0.2);
        Assert.AreEqual(Likely, file.Judge(waterLoss, parent));
        Assert.AreEqual(Likely, file.Judge(singlyCharged, parent));
    }

    // Molecular ions.

    [TestMethod]
    public void LysineIsMolecularIonAndItsFragmentsAreTagged() {
        var file = new TestFile();
        var dimer = file.Add(293.2183, 2e5, (147.1128, 100), (130.0863, 20), (84.0808, 30));
        var lysine = file.Add(147.1128, 1e8, (147.1128, 40), (130.0863, 60), (84.0808, 100));
        var ammoniaLoss = file.Add(130.0863, 4e7, (130.0863, 20), (84.0808, 100));
        var immonium = file.Add(84.0808, 6e7);
        // A weak coeluting ion with a lysine residue.
        var peptide = file.Add(275.2078, 5e4, (147.1128, 100), (84.0808, 80));

        Assert.AreEqual(MolecularIon, file.Judge(lysine, dimer));
        Assert.AreEqual(MolecularIon, file.Judge(lysine, peptide));
        Assert.AreEqual(Likely, file.Judge(ammoniaLoss, lysine));
        Assert.AreEqual(Likely, file.Judge(immonium, lysine));

        InSourceFragmentTag.Refresh(file.Peaks);
        CollectionAssert.AreEquivalent(new[] { ammoniaLoss, immonium },
            file.Peaks.Where(p => p.TagCollection.IsSelected(PeakSpotTag.SUSPECTED_IN_SOURCE_FRAGMENT)).ToArray());
    }

    [TestMethod]
    public void MonomerNextToWeakDimerWithNoisySpectrumIsMolecularIon() {
        // Caffeine. The spectrum of a dimer that is 300 times weaker than its monomer is mostly noise.
        var file = new TestFile();
        var monomer = file.Add(195.0877, 3e8);
        var dimer = file.Add(389.1680, 1e6, (333.4210, 100), (195.0877, 90), (270.6350, 80), (61.3170, 80), (221.7480, 70));
        Assert.AreEqual(MolecularIon, file.Judge(monomer, dimer));
    }

    [TestMethod]
    public void IonIsNotFragmentOfItsOwnLowerDimer() {
        // Tryptophan. Fragments of another ion of the isolation window outweigh the monomer, so that the spectrum does not show a dimer.
        var file = new TestFile();
        var monomer = file.Add(205.0972, 4e8);
        var dimer = file.Add(409.1871, 3e6, (205.0972, 100), (391.1765, 80), (363.1816, 70), (345.1710, 60));
        Assert.AreEqual(Unlikely, file.Judge(monomer, dimer));

        // The dimer also speaks against another lower parent, with or without an MS/MS spectrum, but not against a higher one.
        file = new TestFile();
        monomer = file.Add(205.0972, 1e7);
        var lower = file.Add(367.1500, 2e6, (205.0972, 100));
        var higher = file.Add(385.1606, 2e7, (205.0972, 100));
        Assert.AreEqual(Likely, file.Judge(monomer, lower));
        file.Add(409.1871, 1e5);
        Assert.AreEqual(Unlikely, file.Judge(monomer, lower));
        Assert.AreEqual(Likely, file.Judge(monomer, higher));
    }

    [TestMethod]
    public void HalfOfDisaccharideIsFragmentOfTheHigherParent() {
        // m/z 289.092 is the disaccharide after three losses of water, and has the mass of [2M+H]+ of its fragment 145.050.
        var file = new TestFile();
        var disaccharide = file.Add(325.1129, 4e8, (325.1129, 20), (163.0601, 60), (145.0495, 100));
        var dehydrated = file.Add(289.0918, 2e7, (271.0812, 60), (223.0601, 80), (181.0495, 50), (145.0495, 40));
        var fragment = file.Add(145.0495, 1e8);
        Assert.AreEqual(Unlikely, file.Judge(fragment, dehydrated));
        Assert.AreEqual(Likely, file.Judge(fragment, disaccharide));
    }

    [TestMethod]
    [DataRow(2e8, 4e7, Unlikely, DisplayName = "much higher than the parent")]
    [DataRow(4e7, 4e7, Unlikely, DisplayName = "both molecules are much higher than the parent")]
    [DataRow(4e7, 1e7, Likely, DisplayName = "the other half is low")]
    [DataRow(1e7, 1e7, Likely, DisplayName = "both halves are low")]
    public void MixedClusterIsNotParent(double height, double otherHeight, InSourceFragmentEvidence expected) {
        // [A+B+H]+ of valine (A) and a hexose (B), which is measured as [B+NH4]+.
        var file = new TestFile();
        var cluster = file.Add(298.1496, 7e6, (118.0863, 100));
        var ion = file.Add(118.0863, height);
        file.Add(198.0972, otherHeight);
        Assert.AreEqual(expected, file.Judge(ion, cluster));
    }

    [TestMethod]
    [DataRow(IonMode.Positive, 147.1128, 169.0947, DisplayName = "[M+Na]+")]
    [DataRow(IonMode.Positive, 147.1128, 185.0687, DisplayName = "[M+K]+")]
    [DataRow(IonMode.Positive, 132.1019, 173.1285, DisplayName = "[M+H+ACN]+")]
    [DataRow(IonMode.Positive, 169.0947, 315.2003, DisplayName = "[2M+Na]+ and [M+Na]+")]
    [DataRow(IonMode.Positive, 169.0947, 237.0822, DisplayName = "[M+Na+HCOONa]+")]
    [DataRow(IonMode.Negative, 179.0561, 215.0328, DisplayName = "[M+Cl]-")]
    [DataRow(IonMode.Negative, 179.0561, 225.0616, DisplayName = "[M+HCOO]-")]
    [DataRow(IonMode.Negative, 179.0561, 239.0772, DisplayName = "[M+CH3COO]-")]
    [DataRow(IonMode.Negative, 179.0561, 359.1195, DisplayName = "[2M-H]-")]
    public void AdductAndMultimerAreNotParents(IonMode ionMode, double mz, double adductMz) {
        var file = new TestFile(ionMode);
        var adduct = file.Add(adductMz, 1e5, (mz, 100));
        var ion = file.Add(mz, 1e6);
        Assert.AreEqual(MolecularIon, file.Judge(ion, adduct));
    }

    [TestMethod]
    public void ProtonatedIonIsNotFragmentOfDoublyProtonatedOne() {
        var file = new TestFile();
        var singlyCharged = file.Add(556.2766, 1e5, (278.6419, 100));
        var doublyCharged = file.Add(278.6419, 1e6);
        file.AddIsotopes(doublyCharged, 2, 0.31);
        Assert.AreEqual(MolecularIon, file.Judge(doublyCharged, singlyCharged));
    }

    [TestMethod]
    [DataRow(IonMode.Positive, 21.98194, DisplayName = "sodium")]
    [DataRow(IonMode.Positive, 37.95588, DisplayName = "potassium")]
    [DataRow(IonMode.Negative, 35.97668, DisplayName = "chloride")]
    public void IonWithOwnAdductIsNotFragmentOfAnotherIon(IonMode ionMode, double adductShift) {
        const double mz = 180.0655, parentMz = 342.1183;
        var file = new TestFile(ionMode);
        var parent = file.Add(parentMz, 1e6, (mz, 100));
        var ion = file.Add(mz, 1e5);
        Assert.AreEqual(Likely, file.Judge(ion, parent));

        var adduct = file.Add(mz + adductShift, 3e4);
        Assert.AreEqual(MolecularIon, file.Judge(ion, parent));

        // An ion of the same mass that does not coelute, or has another peak shape, is not its adduct.
        file.SetCorrelation(ion, adduct, 0.5);
        Assert.AreEqual(Likely, file.Judge(ion, parent));
        file.SetCorrelation(ion, adduct, 1.0);
        adduct.ChromXs.RT = new RetentionTime(5.1);
        Assert.AreEqual(Likely, file.Judge(ion, parent));
    }

    [TestMethod]
    public void AmmoniumAdductAndLossOfAmmoniaAreToldApart() {
        // Without other ions the height decides: [M+H]+ next to [M+NH4]+ is high, a loss of NH3 in the source is low.
        Assert.AreEqual(Unlikely, Judge(5e5, null, false));
        Assert.AreEqual(Likely, Judge(1e5, null, false));
        // The heavier ion has its own sodium adduct: it is [M+H]+ and not [M+NH4]+.
        Assert.AreEqual(Likely, Judge(5e5, null, true));
        // A library match decides before the height.
        Assert.AreEqual(MolecularIon, Judge(1e5, "[M+NH4]+", false));
        Assert.AreEqual(Likely, Judge(5e5, "[M+H]+", false));

        static InSourceFragmentEvidence Judge(double height, string? matchedAdduct, bool addSodium) {
            var file = new TestFile();
            var upper = file.Add(204.1230, 1e6, (187.0965, 100));
            var lower = file.Add(187.0965, height);
            if (matchedAdduct != null) file.Match(upper, matchedAdduct);
            if (addSodium) file.Add(204.1230 + 21.98194, 1e5);
            return file.Judge(lower, upper);
        }
    }

    [TestMethod]
    [DataRow(46.0055, "[M+HCOO]-", DisplayName = "HCOOH")]
    [DataRow(35.9767, "[M+Cl]-", DisplayName = "HCl")]
    [DataRow(60.0211, "[M+CH3COO]-", DisplayName = "CH3COOH")]
    public void LibraryMatchTellsAdductFromLossInNegativeMode(double loss, string adduct) {
        var file = new TestFile(IonMode.Negative);
        var parent = file.Add(341.1089, 1e6, (341.1089 - loss, 100));
        var ion = file.Add(341.1089 - loss, 1e5);
        Assert.AreEqual(MolecularIon, file.Judge(ion, parent), "Without a library match it is the adduct.");
        file.Match(parent, adduct);
        Assert.AreEqual(MolecularIon, file.Judge(ion, parent));
        file.Match(parent, "[M-H]-");
        Assert.AreEqual(Likely, file.Judge(ion, parent));
    }

    [TestMethod]
    [DataRow(IonMode.Positive, 369.1730, 271.2062, 5e5, Likely, DisplayName = "H2SO4 of a steroid sulfate")]
    [DataRow(IonMode.Negative, 380.0000, 300.0738, 1e5, Likely, DisplayName = "HBr")]
    [DataRow(IonMode.Negative, 380.0000, 317.0044, 1e5, Likely, DisplayName = "HNO3")]
    [DataRow(IonMode.Negative, 242.0517, 179.0561, 1e6, MolecularIon, DisplayName = "[M+NO3]-")]
    [DataRow(IonMode.Negative, 237.0147, 179.0561, 1e5, MolecularIon, DisplayName = "[M+NaCl-H]-, which is no loss at any height")]
    public void ClusterWithMassOfLossNeedsHeight(IonMode ionMode, double parentMz, double mz, double height, InSourceFragmentEvidence expected) {
        var file = new TestFile(ionMode);
        var parent = file.Add(parentMz, 1e6, (mz, 100));
        var ion = file.Add(mz, height);
        Assert.AreEqual(expected, file.Judge(ion, parent));
    }

    [TestMethod]
    public void DemethylatedCholineLipidInFormateSolventIsLikely() {
        // HCOOCH3, which [M+HCOO]- of a phosphatidylcholine loses, has the mass of CH3COOH.
        var file = new TestFile(IonMode.Negative);
        var formate = file.Add(804.5760, 1e6, (744.5549, 100));
        var fragment = file.Add(744.5549, 1e4);
        Assert.AreEqual(MolecularIon, file.Judge(fragment, formate), "Nothing tells that it is not [M+CH3COO]- and [M-H]-.");
        file.Match(formate, "[M+HCOO]-");
        Assert.AreEqual(Likely, file.Judge(fragment, formate));

        // Another matched formate adduct of the file tells the solvent.
        file = new TestFile(IonMode.Negative);
        formate = file.Add(804.5760, 1e6, (744.5549, 100));
        fragment = file.Add(744.5549, 1e4);
        file.Match(file.Add(832.6073, 1e5), "[M+HCOO]-");
        Assert.AreEqual(Likely, file.Judge(fragment, formate));
    }

    [TestMethod]
    public void HalfOfCovalentMoleculeIsNotItsMonomer() {
        // [M+H-H2O]+ of a disaccharide has the mass of [2M+H]+ of the anhydrohexose fragment.
        var file = new TestFile();
        var disaccharide = file.Add(325.1129, 1e6, (163.0601, 100), (145.0495, 60));
        var low = file.Add(163.0601, 5e4);
        Assert.AreEqual(Likely, file.Judge(low, disaccharide), "The monomer of a noncovalent dimer is not lower than the dimer.");

        file = new TestFile();
        disaccharide = file.Add(325.1129, 1e6, (163.0601, 100), (289.0918, 80), (307.1024, 90));
        var high = file.Add(163.0601, 8e5);
        Assert.AreEqual(Likely, file.Judge(high, disaccharide), "A noncovalent dimer has no products heavier than the monomer.");
    }

    [TestMethod]
    public void LibraryMatchProtectsOnlyWithRetentionTime() {
        var file = new TestFile();
        var parent = file.Add(268.1040, 1e6, (136.0618, 100));
        var adenine = file.Add(136.0618, 1e5);
        file.Match(adenine, "[M+H]+");
        Assert.AreEqual(Likely, file.Judge(adenine, parent), "The fragment of adenosine has the MS/MS spectrum of adenine.");
        file.Match(adenine, "[M+H]+", isRtMatch: true);
        Assert.AreEqual(MolecularIon, file.Judge(adenine, parent));
        file.Match(parent, "[M+H]+", isRtMatch: true);
        Assert.AreEqual(Likely, file.Judge(adenine, parent), "Both are in the library at this retention time.");
    }

    // Neither.

    [TestMethod]
    public void NoisePeaksOfLadderAreUnlikely() {
        // Many peaks of one m/z, one of which is at the retention time of an ion that has this product ion.
        var file = new TestFile();
        var parent = file.Add(148.0604, 1e6, (84.0444, 100));
        var ladder = Enumerable.Range(0, 5).Select(i => file.Add(84.0444, 5e4, 5d + 0.03 * i)).ToArray();
        foreach (var peak in ladder) file.SetCorrelation(peak, parent, 0.4);
        foreach (var peak in ladder) Assert.AreEqual(Unlikely, file.Judge(peak, parent));
        file.SetCorrelation(ladder[0], parent, 0.95);
        Assert.AreEqual(Likely, file.Judge(ladder[0], parent));
    }

    [TestMethod]
    [DataRow(148.0604, 84.0444, 0.82, Likely, DisplayName = "H2O and HCOOH")]
    [DataRow(433.1129, 271.0601, 0.82, Likely, DisplayName = "hexose")]
    [DataRow(148.0604, 84.0444, 0.78, Unlikely, DisplayName = "H2O and HCOOH, poor shape")]
    [DataRow(577.5190, 339.2894, 0.88, Unlikely, DisplayName = "acyl chain")]
    [DataRow(577.5190, 339.2894, 0.92, Likely, DisplayName = "acyl chain, better shape")]
    public void UncommonLossNeedsBetterPeakShape(double parentMz, double mz, double correlation, InSourceFragmentEvidence expected) {
        var file = new TestFile();
        var parent = file.Add(parentMz, 1e6, (mz, 100));
        var ion = file.Add(mz, 1e5);
        file.SetCorrelation(ion, parent, correlation);
        Assert.AreEqual(expected, file.Judge(ion, parent));
    }

    [TestMethod]
    [DataRow(339.2894, 0.5, 0, Likely, DisplayName = "uncommon loss, distinct peak")]
    [DataRow(339.2894, 0.7, 0, Unlikely, DisplayName = "uncommon loss, ripple")]
    [DataRow(339.2894, 0, 30, Unlikely, DisplayName = "uncommon loss, three times the intensity of the product")]
    [DataRow(339.2894, 0, 15, Likely, DisplayName = "uncommon loss, 1.5 times the intensity of the product")]
    [DataRow(559.5085, 0.7, 30, Likely, DisplayName = "H2O")]
    public void UncommonLossNeedsDistinctPeakAndLimitedIntensity(double mz, double edge, double precursor, InSourceFragmentEvidence expected) {
        var file = new TestFile();
        var parent = file.Add(577.5190, 1e6, (mz, 10), (577.5190, precursor), (100.1, 100));
        var ion = file.Add(mz, 1e6);
        ion.PeakFeature.PeakHeightLeft = ion.PeakFeature.PeakHeightRight = edge * 1e6;
        Assert.AreEqual(expected, file.Judge(ion, parent));
    }

    [TestMethod]
    [DataRow(5e6, 0.90, Unlikely, DisplayName = "higher than the parent and five times the intensity of the product")]
    [DataRow(5e6, 0.96, Likely, DisplayName = "the same with nearly identical shapes")]
    [DataRow(2e6, 0.90, Likely, DisplayName = "twice the intensity of the product")]
    public void IonHigherThanParentNeedsMatchingIntensityOrShape(double height, double correlation, InSourceFragmentEvidence expected) {
        var file = new TestFile();
        var parent = file.Add(415.1686, 1e6, (415.1686, 100), (370.1108, 100));
        var ion = file.Add(370.1108, height);
        file.SetCorrelation(ion, parent, correlation);
        Assert.AreEqual(expected, file.Judge(ion, parent));
    }

    [TestMethod]
    [DataRow(IonMode.Positive, 415.1686, 447.1948, DisplayName = "[M+H+CH3OH]+")]
    [DataRow(IonMode.Positive, 437.1505, 469.1767, DisplayName = "[M+Na+CH3OH]+")]
    [DataRow(IonMode.Positive, 415.1686, 479.2210, DisplayName = "[M+H+2CH3OH]+")]
    [DataRow(IonMode.Positive, 415.1686, 475.2261, DisplayName = "[M+H+2-propanol]+")]
    [DataRow(IonMode.Negative, 395.0073, 427.0335, DisplayName = "[M-H+CH3OH]-")]
    [DataRow(IonMode.Negative, 395.0073, 455.0648, DisplayName = "[M-H+2-propanol]-")]
    public void SolventClusterIsNotParent(IonMode ionMode, double mz, double clusterMz) {
        Assert.AreEqual(Unlikely, Judge(8e5, 0), "The cluster falls apart, and the bare ion is high.");
        Assert.AreEqual(Likely, Judge(2e5, 0), "What is left of a cluster is not low.");
        Assert.AreEqual(Likely, Judge(8e5, 30), "A cluster does not survive the collision cell.");

        InSourceFragmentEvidence Judge(double height, double precursor) {
            var file = new TestFile(ionMode);
            var cluster = file.Add(clusterMz, 1e6, (clusterMz, precursor), (mz, 100));
            return file.Judge(file.Add(mz, height), cluster);
        }
    }

    [TestMethod]
    public void LossOfMethanolFromEsterIsLikely() {
        // Methyl chlorogenate loses H2O or CH3OH. A cluster has no product of another loss.
        var file = new TestFile();
        var ester = file.Add(369.1180, 1e6, (351.1074, 70), (337.0918, 100));
        Assert.AreEqual(Likely, file.Judge(file.Add(337.0918, 2e6), ester));

        // The product with water in place of methanol is no such evidence, because clusters exchange them in the collision cell.
        file = new TestFile();
        var cluster = file.Add(447.1948, 1e6, (433.1792, 80), (415.1686, 100));
        Assert.AreEqual(Unlikely, file.Judge(file.Add(415.1686, 2e6), cluster));

        // A molecule has adducts or a library match of its own.
        file = new TestFile();
        var parent = file.Add(447.1948, 1e6, (415.1686, 100));
        var fragment = file.Add(415.1686, 2e6);
        Assert.AreEqual(Unlikely, file.Judge(fragment, parent));
        file.Match(parent, "[M+H]+");
        Assert.AreEqual(Likely, file.Judge(fragment, parent));
        file = new TestFile();
        parent = file.Add(447.1948, 1e6, (415.1686, 100));
        fragment = file.Add(415.1686, 2e6);
        file.Add(447.1948 + 21.98194, 1e5);
        Assert.AreEqual(Likely, file.Judge(fragment, parent));
    }

    [TestMethod]
    public void SolventClusterOfFragmentDoesNotHideItsParent() {
        var file = new TestFile();
        var parent = file.Add(502.2006, 1e6, (415.1686, 100));
        var cluster = file.Add(447.1948, 1e6, (415.1686, 100));
        var fragment = file.Add(415.1686, 1e6);
        Assert.AreEqual(Unlikely, file.Judge(fragment, cluster));
        Assert.AreEqual(Likely, file.Judge(fragment, parent));
    }

    [TestMethod]
    [DataRow(IonMode.Positive, 8e5, 30, 0, Likely, DisplayName = "no cluster with methanol")]
    [DataRow(IonMode.Positive, 8e5, 30, 3e5, Unlikely, DisplayName = "clusters with water and methanol")]
    [DataRow(IonMode.Negative, 8e5, 30, 3e5, Unlikely, DisplayName = "clusters with water and methanol, negative mode")]
    [DataRow(IonMode.Positive, 8e5, 30, 1e5, Likely, DisplayName = "the cluster with methanol is low")]
    [DataRow(IonMode.Positive, 8e5, 60, 3e5, Likely, DisplayName = "the precursor survives")]
    [DataRow(IonMode.Positive, 2e5, 30, 3e5, Likely, DisplayName = "the ion is low")]
    public void HydrateHasClusterWithMethanolToo(IonMode ionMode, double height, double precursor, double methanolCluster, InSourceFragmentEvidence expected) {
        var file = new TestFile(ionMode);
        var hydrate = file.Add(433.1792, 1e6, (433.1792, precursor), (415.1686, 100));
        file.AddTrace(447.1948, methanolCluster);
        Assert.AreEqual(expected, file.Judge(file.Add(415.1686, height), hydrate));
    }

    [TestMethod]
    public void MetalIonsExchangeLigands() {
        // [Ag(HCOOH)]+ and [Ag(H2O)]+ differ by CO. The ion is known as a solvated metal by its next cluster, [Ag(H2O)2]+.
        var file = new TestFile();
        var formicAcid = file.Add(152.9100, 1e6, (124.9151, 100));
        var water = file.Add(124.9151, 5e4);
        Assert.AreEqual(Likely, file.Judge(water, formicAcid));
        file.AddTrace(142.9256, 2e4);
        Assert.AreEqual(Unlikely, file.Judge(water, formicAcid));

        // An organic ion can take up water after the loss of CO.
        file = new TestFile();
        var parent = file.Add(443.1635, 1e6, (415.1686, 100));
        var fragment = file.Add(415.1686, 5e4);
        file.AddTrace(433.1792, 2e4);
        Assert.AreEqual(Likely, file.Judge(fragment, parent));
    }

    [TestMethod]
    [DataRow(4.4e6, 14, 19, Likely, DisplayName = "4.4 times as high; product and precursor alike")]
    [DataRow(4.4e6, 14, 100, Unlikely, DisplayName = "4.4 times as high; the parent survives in MS/MS")]
    [DataRow(9e6, 100, 0, Likely, DisplayName = "9 times as high; no precursor left")]
    [DataRow(1.1e7, 100, 0, Unlikely, DisplayName = "11 times as high")]
    public void HeightIsLimitedByParent(double height, double product, double precursor, InSourceFragmentEvidence expected) {
        // Loss of water in the source and in the collision cell.
        var file = new TestFile();
        var parent = file.Add(307.1024, 1e6, (307.1024, precursor), (289.0918, product), (145.0495, 100));
        var ion = file.Add(289.0918, height);
        Assert.AreEqual(expected, file.Judge(ion, parent));
    }

    [TestMethod]
    [DataRow(147.0764, 130.0650, 130.0499, 1e4, DisplayName = "the product ion is another ion")]
    [DataRow(204.1230, 191.1180, 191.1180, 1e4, DisplayName = "no loss of 13.005")]
    [DataRow(300.2000, 299.2160, 299.2160, 1e4, DisplayName = "neighbor in the isolation window")]
    [DataRow(178.0500, 157.0340, 157.0340, 1e4, DisplayName = "no loss of 21.016")]
    [DataRow(148.0604, 84.0444, 84.0444, 6e7, DisplayName = "much more intense than the parent can give")]
    public void ChanceMatchIsUnlikely(double parentMz, double mz, double productMz, double height) {
        var file = new TestFile();
        var parent = file.Add(parentMz, 1e6, (parentMz, 50), (productMz, 100));
        var ion = file.Add(mz, height);
        Assert.AreEqual(Unlikely, file.Judge(ion, parent));
    }

    [TestMethod]
    public void IonWithMoreChargesThanParentIsUnlikely() {
        var file = new TestFile();
        var parent = file.Add(500.2500, 1e6, (400.2000, 100));
        file.AddIsotopes(parent, 1, 0.3);
        var ion = file.Add(400.2000, 1e5);
        file.AddIsotopes(ion, 2, 0.45);
        Assert.AreEqual(Unlikely, file.Judge(ion, parent));
        // An annotation overwrites the stored charge, which must not matter.
        ion.PeakCharacter.Charge = 1;
        Assert.AreEqual(Unlikely, file.Judge(ion, parent));
    }

    [TestMethod]
    public void WeakIonBetweenIsotopesIsNotDoubleCharge() {
        var file = new TestFile();
        var ion = file.Add(760.5851, 1e6);
        file.AddIsotopes(ion, 2, 0.02);
        Assert.AreEqual(0, InSourceFragmentDetector.EstimateCharges(file.Peaks)[ion.PeakID]);
    }

    // The judgment as a whole.

    [TestMethod]
    public void OnlyTheLinkOfTheLighterIonIsChanged() {
        var file = new TestFile();
        var parent = file.Add(148.0604, 1e6, (130.0499, 100));
        var fragment = file.Add(130.0499, 1e5);
        var similar = new LinkedPeakFeature { LinkedPeakID = parent.PeakID, Character = PeakLinkFeatureEnum.ChromSimilar };
        fragment.PeakCharacter.PeakLinks.Add(similar);
        var adduct = fragment.AdductType;
        Assert.AreEqual(Likely, file.Judge(fragment, parent));
        Assert.AreEqual(InSourceFragmentEvidence.NotEvaluated, similar.InSourceFragment);
        Assert.AreEqual(InSourceFragmentEvidence.NotEvaluated, parent.PeakCharacter.PeakLinks.Single().InSourceFragment);
        CollectionAssert.AreEqual(new[] { PeakLinkFeatureEnum.FoundInUpperMsMs, PeakLinkFeatureEnum.ChromSimilar },
            fragment.PeakCharacter.PeakLinks.Select(link => link.Character).ToArray());
        Assert.AreEqual(1, fragment.PeakCharacter.Charge);
        Assert.AreSame(adduct, fragment.AdductType);
    }

    [TestMethod]
    public void InfusionIsJudgedWithoutPeakShape() {
        var file = new TestFile();
        var dimer = file.Add(293.2183, 2e5, (147.1128, 100));
        var lysine = file.Add(147.1128, 1e8, (130.0863, 100));
        var fragment = file.Add(130.0863, 1e7);
        // All ions are together: an ion with the mass of the sodium adduct is no evidence.
        file.Add(130.0863 + 21.98194, 1e5);
        file.Link(lysine, dimer);
        file.Link(fragment, lysine);
        new InSourceFragmentDetector(IonMode.Positive, new Evaluator()).Judge(file.Peaks, null);
        Assert.AreEqual(MolecularIon, lysine.PeakCharacter.PeakLinks.Single(l => l.LinkedPeakID == dimer.PeakID).InSourceFragment);
        Assert.AreEqual(Likely, fragment.PeakCharacter.PeakLinks.Single().InSourceFragment);
    }

    [TestMethod]
    [DataRow(0d, 0.99, 1d)]
    [DataRow(0.05, -1d, 0.8)]
    public void PeakShapesAreComparedInTheRawData(double shift, double minimum, double maximum) {
        // Two peaks of 0.1 min width with a scan every 0.01 min.
        var spectra = Enumerable.Range(0, 61).Select(i => {
            var rt = 4.7 + 0.01 * i;
            return new RawSpectrum {
                Index = i, OriginalIndex = i, ScanNumber = i, MsLevel = 1, ScanStartTime = rt, ScanPolarity = ScanPolarity.Positive,
                Spectrum = new[] {
                    new RawPeakElement { Mz = 130.0863, Intensity = 1e5 * Math.Exp(-Math.Pow((rt - 5) / 0.025, 2) / 2) },
                    new RawPeakElement { Mz = 147.1128, Intensity = 1e6 * Math.Exp(-Math.Pow((rt - 5 - shift) / 0.025, 2) / 2) },
                },
            };
        }).ToArray();
        var file = new TestFile();
        var parent = file.Add(147.1128, 1e6, 5d + shift);
        var fragment = file.Add(130.0863, 1e5);
        var actual = InSourceFragmentDetector.CorrelatePeakShapes(new RawSpectra(spectra, IonMode.Positive, AcquisitionType.DDA), fragment, parent, 0.01, ChromXType.RT, ChromXUnit.Min);
        Assert.IsTrue(actual >= minimum && actual <= maximum, $"r = {actual}");
    }

    [TestMethod]
    [DataRow(4e5, Unlikely)]
    [DataRow(0d, Likely)]
    public void ClusterWithMethanolIsReadFromTheRawData(double methanolCluster, InSourceFragmentEvidence expected) {
        var spectra = Enumerable.Range(0, 61).Select(i => {
            var rt = 4.7 + 0.01 * i;
            var shape = Math.Exp(-Math.Pow((rt - 5) / 0.025, 2) / 2);
            return new RawSpectrum {
                Index = i, OriginalIndex = i, ScanNumber = i, MsLevel = 1, ScanStartTime = rt, ScanPolarity = ScanPolarity.Positive,
                Spectrum = new[] {
                    new RawPeakElement { Mz = 415.1686, Intensity = 8e5 * shape },
                    new RawPeakElement { Mz = 433.1792, Intensity = 1e6 * shape },
                    new RawPeakElement { Mz = 447.1948, Intensity = methanolCluster * shape },
                },
            };
        }).ToArray();
        var file = new TestFile();
        var hydrate = file.Add(433.1792, 1e6, (433.1792, 30), (415.1686, 100));
        var ion = file.Add(415.1686, 8e5);
        file.Link(ion, hydrate);
        new InSourceFragmentDetector(IonMode.Positive, new Evaluator()).Judge(
            file.Peaks, null, new RawSpectra(spectra, IonMode.Positive, AcquisitionType.DDA), 0.01, 0.0177);
        Assert.AreEqual(expected, ion.PeakCharacter.PeakLinks.Single().InSourceFragment);
    }

    [TestMethod]
    [DataRow(18.0106, true, DisplayName = "H2O")]
    [DataRow(17.0265, true, DisplayName = "NH3")]
    [DataRow(15.0235, true, DisplayName = "CH3")]
    [DataRow(27.9949, true, DisplayName = "CO")]
    [DataRow(59.0735, true, DisplayName = "N(CH3)3")]
    [DataRow(97.9769, true, DisplayName = "H3PO4")]
    [DataRow(141.0191, true, DisplayName = "phosphoethanolamine")]
    [DataRow(162.0528, true, DisplayName = "hexose")]
    [DataRow(176.0321, true, DisplayName = "glucuronic acid")]
    [DataRow(282.2559, true, DisplayName = "FA 18:1")]
    [DataRow(42.0218, true, DisplayName = "cyanamide")]
    [DataRow(49.9923, true, DisplayName = "CH3Cl")]
    [DataRow(28.0061, true, DisplayName = "N2")]
    [DataRow(39.9949, false, DisplayName = "C2O")]
    [DataRow(45.0015, false, DisplayName = "FCN")]
    [DataRow(46.0167, false, DisplayName = "N2 and H2O")]
    [DataRow(1.0034, false, DisplayName = "isotope")]
    [DataRow(9.0053, false)]
    [DataRow(12.9950, false)]
    [DataRow(21.9819, false, DisplayName = "Na for H")]
    [DataRow(37.9559, false, DisplayName = "K for H")]
    [DataRow(250.5000, false)]
    public void NeutralLossHasPossibleMass(double mass, bool expected) {
        Assert.AreEqual(expected, NeutralLossFeasibility.IsFeasible(mass, 0.003));
    }

    [TestMethod]
    [DataRow(18.0106, true, DisplayName = "H2O")]
    [DataRow(54.0317, true, DisplayName = "3 H2O")]
    [DataRow(64.0160, true, DisplayName = "H2O and HCOOH")]
    [DataRow(97.9769, true, DisplayName = "H3PO4")]
    [DataRow(162.0528, true, DisplayName = "hexose")]
    [DataRow(203.0794, true, DisplayName = "N-acetylhexosamine")]
    [DataRow(141.0191, false, DisplayName = "phosphoethanolamine")]
    [DataRow(238.2297, false, DisplayName = "ketene of FA 16:0")]
    [DataRow(1.0034, false, DisplayName = "isotope")]
    public void CommonLossIsSmallMoleculeOrSugar(double mass, bool expected) {
        Assert.AreEqual(expected, NeutralLossFeasibility.IsCommon(mass, 0.003));
    }

    [TestMethod]
    public void LinkOfEarlierVersionIsReadAsNotEvaluated() {
        var earlier = MessagePackSerializer.Serialize(new object[] { 21, (int)PeakLinkFeatureEnum.FoundInUpperMsMs });
        var read = MessagePackSerializer.Deserialize<LinkedPeakFeature>(earlier);
        Assert.AreEqual(21, read.LinkedPeakID);
        Assert.AreEqual(PeakLinkFeatureEnum.FoundInUpperMsMs, read.Character);
        Assert.AreEqual(InSourceFragmentEvidence.NotEvaluated, read.InSourceFragment);

        read.InSourceFragment = Likely;
        Assert.AreEqual(Likely, MessagePackSerializer.Deserialize<LinkedPeakFeature>(MessagePackSerializer.Serialize(read)).InSourceFragment);
    }

    private sealed class TestFile
    {
        private readonly IonMode _ionMode;
        private readonly Dictionary<(int, int), double> _correlations = new Dictionary<(int, int), double>();
        private readonly List<(double Mz, double Height)> _traces = new List<(double, double)>();

        public TestFile(IonMode ionMode = IonMode.Positive) {
            _ionMode = ionMode;
        }

        public List<ChromatogramPeakFeature> Peaks { get; } = new List<ChromatogramPeakFeature>();

        public ChromatogramPeakFeature Add(double mz, double height, params (double Mz, double Intensity)[] spectrum) => Add(mz, height, 5d, spectrum);

        public ChromatogramPeakFeature Add(double mz, double height, double rt, params (double Mz, double Intensity)[] spectrum) {
            var peak = new ChromatogramPeakFeature(new BaseChromatogramPeakFeature {
                Mass = mz,
                PeakHeightTop = height,
                ChromXsLeft = new ChromXs(rt - 0.05),
                ChromXsTop = new ChromXs(rt),
                ChromXsRight = new ChromXs(rt + 0.05),
            }) {
                PeakID = 10 * Peaks.Count + 3,
                IonMode = _ionMode,
                MS2RawSpectrumID = spectrum.Length > 0 ? 1 : -1,
                Spectrum = spectrum.Select(p => new SpectrumPeak(p.Mz, p.Intensity)).ToList(),
            };
            peak.PeakCharacter.Charge = 1;
            Peaks.Add(peak);
            return peak;
        }

        public void AddIsotopes(ChromatogramPeakFeature peak, int charge, double ratio) {
            for (var i = 1; i <= 2; i++) {
                var isotope = Add(peak.PeakFeature.Mass + i * 1.00335 / charge, peak.PeakFeature.PeakHeightTop * Math.Pow(ratio, i));
                isotope.PeakCharacter.IsotopeWeightNumber = i;
                isotope.PeakCharacter.IsotopeParentPeakID = peak.PeakID;
            }
        }

        public void Match(ChromatogramPeakFeature peak, string adduct, bool isRtMatch = false) {
            peak.MatchResults.ClearResults();
            peak.MatchResults.AddResult(new MsScanMatchResult { Source = SourceType.MspDB, IsReferenceMatched = true, IsRtMatch = isRtMatch, Priority = 1 });
            peak.SetAdductType(AdductIon.GetAdductIon(adduct));
        }

        /// <summary>A coeluting ion that has no detected peak.</summary>
        public void AddTrace(double mz, double height) => _traces.Add((mz, height));

        public void SetCorrelation(ChromatogramPeakFeature a, ChromatogramPeakFeature b, double value) {
            _correlations[(a.PeakID, b.PeakID)] = _correlations[(b.PeakID, a.PeakID)] = value;
        }

        public void Link(ChromatogramPeakFeature lower, ChromatogramPeakFeature upper) {
            if (lower.PeakCharacter.PeakLinks.Any(l => l.LinkedPeakID == upper.PeakID && l.Character == PeakLinkFeatureEnum.FoundInUpperMsMs)) return;
            lower.PeakCharacter.PeakLinks.Insert(0, new LinkedPeakFeature { LinkedPeakID = upper.PeakID, Character = PeakLinkFeatureEnum.FoundInUpperMsMs });
            upper.PeakCharacter.PeakLinks.Insert(0, new LinkedPeakFeature { LinkedPeakID = lower.PeakID, Character = PeakLinkFeatureEnum.FoundInUpperMsMs });
        }

        public InSourceFragmentEvidence Judge(ChromatogramPeakFeature lower, ChromatogramPeakFeature upper) {
            Link(lower, upper);
            new InSourceFragmentDetector(_ionMode, new Evaluator()).Judge(
                Peaks,
                peak => peak.Spectrum,
                (a, b) => Math.Abs(a.ChromXs.RT.Value - b.ChromXs.RT.Value) <= 0.0177,
                (a, b) => _correlations.TryGetValue((a.PeakID, b.PeakID), out var value) ? value : 1d,
                (_, mz) => (1d, _traces.Where(trace => Math.Abs(trace.Mz - mz) <= 0.01).Sum(trace => trace.Height)));
            return lower.PeakCharacter.PeakLinks.Single(l => l.LinkedPeakID == upper.PeakID && l.Character == PeakLinkFeatureEnum.FoundInUpperMsMs).InSourceFragment;
        }
    }

    private sealed class Evaluator : IMatchResultEvaluator<MsScanMatchResult>
    {
        public List<MsScanMatchResult> FilterByThreshold(IEnumerable<MsScanMatchResult> results) => results.ToList();
        public bool IsAnnotationSuggested(MsScanMatchResult result) => result.IsAnnotationSuggested;
        public bool IsReferenceMatched(MsScanMatchResult result) => result.IsReferenceMatched;
        public List<MsScanMatchResult> SelectReferenceMatchResults(IEnumerable<MsScanMatchResult> results) => results.Where(IsReferenceMatched).ToList();
        public MsScanMatchResult SelectTopHit(IEnumerable<MsScanMatchResult> results) => results.First();
    }
}
