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

    // The examples without a compound name are invented, and all heights are: only their ratios matter.
    // An amino acid, its dimer and what is left of it after the loss of NH3, and of NH3 and HCOOH.
    private const double AminoAcid = 248.0975, AminoAcidDimer = 495.1877, WithoutAmmonia = 231.0710, WithoutAmmoniaAndFormicAcid = 185.0655;
    // A molecule of two equal units (189.0525) with two H2O, the same after the loss of one and two H2O, and one unit with and without H2O.
    private const double TwoUnits = 415.1334, TwoUnitsLess1Water = 397.1228, TwoUnitsLess2Water = 379.1123, UnitWithWater = 208.0703, Unit = 190.0598;

    // Likely in-source fragments.

    [TestMethod]
    [DataRow(IonMode.Positive, AminoAcid, AminoAcid - 18.0106, DisplayName = "[M+H-H2O]+")]
    [DataRow(IonMode.Positive, AminoAcid, WithoutAmmonia, DisplayName = "[M+H-NH3]+")]
    [DataRow(IonMode.Positive, AminoAcid, WithoutAmmoniaAndFormicAcid, DisplayName = "loss of NH3 and HCOOH")]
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
    public void AminoAcidIsMolecularIonAndItsFragmentsAreTagged() {
        var file = new TestFile();
        var dimer = file.Add(AminoAcidDimer, 1e4, (AminoAcid, 100), (WithoutAmmonia, 30), (WithoutAmmoniaAndFormicAcid, 20));
        var aminoAcid = file.Add(AminoAcid, 1e6, (AminoAcid, 50), (WithoutAmmonia, 100), (WithoutAmmoniaAndFormicAcid, 80));
        var ammoniaLoss = file.Add(WithoutAmmonia, 5e5, (WithoutAmmonia, 50), (WithoutAmmoniaAndFormicAcid, 100));
        var immonium = file.Add(WithoutAmmoniaAndFormicAcid, 3e5);
        // A weak coeluting ion with this amino acid as a residue.
        var peptide = file.Add(AminoAcid + 113.0841, 2e4, (AminoAcid, 100), (WithoutAmmoniaAndFormicAcid, 50));

        Assert.AreEqual(MolecularIon, file.Judge(aminoAcid, dimer));
        Assert.AreEqual(MolecularIon, file.Judge(aminoAcid, peptide));
        Assert.AreEqual(Likely, file.Judge(ammoniaLoss, aminoAcid));
        Assert.AreEqual(Likely, file.Judge(immonium, aminoAcid));

        InSourceFragmentTag.Refresh(file.Peaks);
        CollectionAssert.AreEquivalent(new[] { ammoniaLoss, immonium },
            file.Peaks.Where(p => p.TagCollection.IsSelected(PeakSpotTag.SUSPECTED_IN_SOURCE_FRAGMENT)).ToArray());
    }

    [TestMethod]
    public void MonomerNextToWeakDimerWithNoisySpectrumIsMolecularIon() {
        // The spectrum of a dimer that is 200 times weaker than its monomer is mostly noise.
        var file = new TestFile();
        var monomer = file.Add(AminoAcid, 1e6);
        var dimer = file.Add(AminoAcidDimer, 5e3, (412.7000, 100), (AminoAcid, 70), (318.4000, 60), (77.9000, 60), (265.8000, 60));
        Assert.AreEqual(MolecularIon, file.Judge(monomer, dimer));
    }

    [TestMethod]
    public void IonIsNotFragmentOfItsOwnLowerDimer() {
        // Fragments of another ion of the isolation window outweigh the monomer, so that the spectrum does not show a dimer.
        var file = new TestFile();
        var monomer = file.Add(AminoAcid, 1e6);
        var dimer = file.Add(AminoAcidDimer, 1e4, (AminoAcid, 100), (AminoAcidDimer - 18.0106, 90), (AminoAcidDimer - 46.0055, 90), (AminoAcidDimer - 64.0160, 90));
        Assert.AreEqual(Unlikely, file.Judge(monomer, dimer));

        // The dimer also speaks against another lower parent, with or without an MS/MS spectrum, but not against a higher one.
        file = new TestFile();
        monomer = file.Add(AminoAcid, 1e6);
        var lower = file.Add(AminoAcid + 162.0528, 5e5, (AminoAcid, 100));
        var higher = file.Add(AminoAcid + 180.0634, 3e6, (AminoAcid, 100));
        Assert.AreEqual(Likely, file.Judge(monomer, lower));
        file.Add(AminoAcidDimer, 1e4);
        Assert.AreEqual(Unlikely, file.Judge(monomer, lower));
        Assert.AreEqual(Likely, file.Judge(monomer, higher));
    }

    [TestMethod]
    public void HalfOfMoleculeOfTwoUnitsIsFragmentOfTheHigherParent() {
        // The dehydrated molecule has the mass of [2M+H]+ of its fragment.
        var file = new TestFile();
        var molecule = file.Add(TwoUnits, 1e6, (TwoUnits, 30), (UnitWithWater, 50), (Unit, 100));
        var dehydrated = file.Add(TwoUnitsLess2Water, 5e4, (TwoUnitsLess2Water - 18.0106, 90), (TwoUnitsLess2Water - 46.0055, 100), (Unit, 50));
        var fragment = file.Add(Unit, 2e5);
        Assert.AreEqual(Unlikely, file.Judge(fragment, dehydrated));
        Assert.AreEqual(Likely, file.Judge(fragment, molecule));
    }

    [TestMethod]
    [DataRow(3e7, 6e6, Unlikely, DisplayName = "much higher than the parent")]
    [DataRow(6e6, 6e6, Unlikely, DisplayName = "both molecules are much higher than the parent")]
    [DataRow(6e6, 2e6, Likely, DisplayName = "the other half is low")]
    [DataRow(2e6, 2e6, Likely, DisplayName = "both halves are low")]
    public void MixedClusterIsNotParent(double height, double otherHeight, InSourceFragmentEvidence expected) {
        // [A+B+H]+ of the amino acid (A) and a deoxyhexose (B, 164.0685), which is measured as [B+NH4]+.
        var file = new TestFile();
        var cluster = file.Add(AminoAcid + 164.0685, 1e6, (AminoAcid, 100));
        var ion = file.Add(AminoAcid, height);
        file.Add(164.0685 + 18.0338, otherHeight);
        Assert.AreEqual(expected, file.Judge(ion, cluster));
    }

    [TestMethod]
    [DataRow(IonMode.Positive, AminoAcid, 270.0794, DisplayName = "[M+Na]+")]
    [DataRow(IonMode.Positive, AminoAcid, 286.0534, DisplayName = "[M+K]+")]
    [DataRow(IonMode.Positive, AminoAcid, 289.1240, DisplayName = "[M+H+ACN]+")]
    [DataRow(IonMode.Positive, 270.0794, 517.1696, DisplayName = "[2M+Na]+ and [M+Na]+")]
    [DataRow(IonMode.Positive, 270.0794, 338.0668, DisplayName = "[M+Na+HCOONa]+")]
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
        const double mz = AminoAcid, parentMz = AminoAcid + 162.0528;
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
            var upper = file.Add(AminoAcid, 1e6, (WithoutAmmonia, 100));
            var lower = file.Add(WithoutAmmonia, height);
            if (matchedAdduct != null) file.Match(upper, matchedAdduct);
            if (addSodium) file.Add(AminoAcid + 21.98194, 1e5);
            return file.Judge(lower, upper);
        }
    }

    [TestMethod]
    [DataRow(46.0055, "[M+HCOO]-", DisplayName = "HCOOH")]
    [DataRow(35.9767, "[M+Cl]-", DisplayName = "HCl")]
    [DataRow(60.0211, "[M+CH3COO]-", DisplayName = "CH3COOH")]
    public void LibraryMatchTellsAdductFromLossInNegativeMode(double loss, string adduct) {
        const double parentMz = 397.1500;
        var file = new TestFile(IonMode.Negative);
        var parent = file.Add(parentMz, 1e6, (parentMz - loss, 100));
        var ion = file.Add(parentMz - loss, 1e5);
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
        // As the dehydrated ion of an oligosaccharide, the molecule has the mass of [2M+H]+ of its fragment.
        var file = new TestFile();
        var molecule = file.Add(TwoUnits, 1e6, (UnitWithWater, 100), (Unit, 50));
        var low = file.Add(UnitWithWater, 5e4);
        Assert.AreEqual(Likely, file.Judge(low, molecule), "The monomer of a noncovalent dimer is not lower than the dimer.");

        file = new TestFile();
        molecule = file.Add(TwoUnits, 1e6, (UnitWithWater, 100), (TwoUnitsLess2Water, 90), (TwoUnitsLess1Water, 90));
        var high = file.Add(UnitWithWater, 7e5);
        Assert.AreEqual(Likely, file.Judge(high, molecule), "A noncovalent dimer has no products heavier than the monomer.");
    }

    [TestMethod]
    public void LibraryMatchProtectsOnlyWithRetentionTime() {
        var file = new TestFile();
        var parent = file.Add(286.0946, 1e6, (154.0523, 100));
        var nucleobase = file.Add(154.0523, 1e5);
        file.Match(nucleobase, "[M+H]+");
        Assert.AreEqual(Likely, file.Judge(nucleobase, parent), "The fragment of a nucleoside has the MS/MS spectrum of the free nucleobase.");
        file.Match(nucleobase, "[M+H]+", isRtMatch: true);
        Assert.AreEqual(MolecularIon, file.Judge(nucleobase, parent));
        file.Match(parent, "[M+H]+", isRtMatch: true);
        Assert.AreEqual(Likely, file.Judge(nucleobase, parent), "Both are in the library at this retention time.");
    }

    // Neither.

    [TestMethod]
    public void NoisePeaksOfLadderAreUnlikely() {
        // Many peaks of one m/z, one of which is at the retention time of an ion that has this product ion.
        var file = new TestFile();
        var parent = file.Add(AminoAcid, 1e6, (WithoutAmmoniaAndFormicAcid, 100));
        var ladder = Enumerable.Range(0, 5).Select(i => file.Add(WithoutAmmoniaAndFormicAcid, 5e4, 5d + 0.03 * i)).ToArray();
        foreach (var peak in ladder) file.SetCorrelation(peak, parent, 0.4);
        foreach (var peak in ladder) Assert.AreEqual(Unlikely, file.Judge(peak, parent));
        file.SetCorrelation(ladder[0], parent, 0.95);
        Assert.AreEqual(Likely, file.Judge(ladder[0], parent));
    }

    [TestMethod]
    [DataRow(AminoAcid, AminoAcid - 64.0160, 0.82, Likely, DisplayName = "H2O and HCOOH")]
    [DataRow(433.1129, 271.0601, 0.82, Likely, DisplayName = "hexose")]
    [DataRow(AminoAcid, AminoAcid - 64.0160, 0.78, Unlikely, DisplayName = "H2O and HCOOH, poor shape")]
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
    [DataRow(5e6, 20, 30, Likely, DisplayName = "5 times as high; product and precursor alike")]
    [DataRow(5e6, 20, 100, Unlikely, DisplayName = "5 times as high; the parent survives in MS/MS")]
    [DataRow(9e6, 100, 0, Likely, DisplayName = "9 times as high; no precursor left")]
    [DataRow(1.1e7, 100, 0, Unlikely, DisplayName = "11 times as high")]
    public void HeightIsLimitedByParent(double height, double product, double precursor, InSourceFragmentEvidence expected) {
        // Loss of water in the source and in the collision cell.
        var file = new TestFile();
        var parent = file.Add(TwoUnits, 1e6, (TwoUnits, precursor), (TwoUnitsLess1Water, product), (Unit, 100));
        var ion = file.Add(TwoUnitsLess1Water, height);
        Assert.AreEqual(expected, file.Judge(ion, parent));
    }

    [TestMethod]
    [DataRow(AminoAcid, AminoAcid - 27.9949, AminoAcid - 28.0061, 1e4, DisplayName = "the product ion is another ion: a loss of N2, not CO")]
    [DataRow(AminoAcid, AminoAcid - 13.0050, AminoAcid - 13.0050, 1e4, DisplayName = "no loss of 13.005")]
    [DataRow(300.2500, 299.2660, 299.2660, 1e4, DisplayName = "neighbor in the isolation window")]
    [DataRow(177.0500, 156.0340, 156.0340, 1e4, DisplayName = "no loss of 21.016")]
    [DataRow(AminoAcid, WithoutAmmoniaAndFormicAcid, WithoutAmmoniaAndFormicAcid, 2e7, DisplayName = "much more intense than the parent can give")]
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
        var parent = file.Add(AminoAcid, 1e6, (WithoutAmmonia, 100));
        var fragment = file.Add(WithoutAmmonia, 1e5);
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
        var dimer = file.Add(AminoAcidDimer, 1e4, (AminoAcid, 100));
        var aminoAcid = file.Add(AminoAcid, 1e6, (WithoutAmmonia, 100));
        var fragment = file.Add(WithoutAmmonia, 2e5);
        // All ions are together: an ion with the mass of the sodium adduct is no evidence.
        file.Add(WithoutAmmonia + 21.98194, 1e4);
        file.Link(aminoAcid, dimer);
        file.Link(fragment, aminoAcid);
        new InSourceFragmentDetector(IonMode.Positive, new Evaluator()).Judge(file.Peaks, null);
        Assert.AreEqual(MolecularIon, aminoAcid.PeakCharacter.PeakLinks.Single(l => l.LinkedPeakID == dimer.PeakID).InSourceFragment);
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
                    new RawPeakElement { Mz = WithoutAmmonia, Intensity = 1e5 * Math.Exp(-Math.Pow((rt - 5) / 0.025, 2) / 2) },
                    new RawPeakElement { Mz = AminoAcid, Intensity = 1e6 * Math.Exp(-Math.Pow((rt - 5 - shift) / 0.025, 2) / 2) },
                },
            };
        }).ToArray();
        var file = new TestFile();
        var parent = file.Add(AminoAcid, 1e6, 5d + shift);
        var fragment = file.Add(WithoutAmmonia, 1e5);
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
