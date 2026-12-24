#nullable enable
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Rfx.Riken.OsakaUniv;
using Riken.Metabolomics.MsfinderCommon.Utility;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Riken.Metabolomics.MsfinderCommon.Tests;

/// <summary>
/// The reversed spectrum is the background of FseaNonsignificantDef.ReverseSpectrum only; the other two definitions
/// must not pay for it (its neutral losses are all pairs of product ions).
/// </summary>
[TestClass]
public class OverRepresentationBackgroundTests
{
    private static readonly AdductIon Adduct = AdductIonParcer.GetAdductIonBean("[M-H]-");

    [DataTestMethod]
    [DataRow(FseaNonsignificantDef.OntologySpace)]
    [DataRow(FseaNonsignificantDef.LowAbundantIons)]
    public void ReversedSpectrumIsNotMadeWhenItIsNotTheBackground(FseaNonsignificantDef background) {
        var param = new AnalysisParamOfMsfinder { FseanonsignificantDef = background };

        // Assigning the reversed spectrum needs the fragment libraries, so without them it would throw.
        ChemicalOntologyAnnotation.GetSignificantChemicalOntologies(CreateResult(), FileStorageUtility.GetChemicalOntologyDB(), IonMode.Negative, param, Adduct, null, null);
    }

    [TestMethod]
    public void ReversedSpectrumIsMadeWhenItIsTheBackground() {
        var param = new AnalysisParamOfMsfinder { FseanonsignificantDef = FseaNonsignificantDef.ReverseSpectrum };

        Assert.ThrowsException<NullReferenceException>(() =>
            ChemicalOntologyAnnotation.GetSignificantChemicalOntologies(CreateResult(), FileStorageUtility.GetChemicalOntologyDB(), IonMode.Negative, param, Adduct, null, null));
        Assert.IsNotNull(ChemicalOntologyAnnotation.GetSignificantChemicalOntologies(CreateResult(), FileStorageUtility.GetChemicalOntologyDB(), IonMode.Negative, param, Adduct,
            FileStorageUtility.GetProductIonDB(), FileStorageUtility.GetNeutralLossDB()));
    }

    private static FormulaResult CreateResult() => new FormulaResult {
        Formula = FormulaStringParcer.OrganicElementsReader("C27H30O16"),
        ProductIonResult = new[] { 151.0037, 178.9986, 255.0299, 271.0248, 300.0276 }.Select(n => new ProductIon {
            Mass = n, Intensity = 100, Formula = FormulaStringParcer.OrganicElementsReader("C7H4O4"), CandidateOntologies = new List<string> { "Flavonols" },
        }).ToList(),
        NeutralLossResult = new List<NeutralLoss>(),
    };
}
