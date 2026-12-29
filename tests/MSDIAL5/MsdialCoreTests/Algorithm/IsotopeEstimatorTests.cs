using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.DataObj.Result;
using CompMs.Common.Enum;
using CompMs.Common.FormulaGenerator.DataObj;
using CompMs.Common.FormulaGenerator.Function;
using CompMs.Common.Parser;
using CompMs.MsdialCore.Algorithm.Annotation;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;

namespace CompMs.MsdialCore.Algorithm.Tests;

[TestClass()]
public class IsotopeEstimatorTests
{
    // basic condition
    [TestMethod()]
    public void EstimateIsotopesTest1() {
        var iupac = IupacResourceParser.GetIUPACDatabase();
        var param = new ParameterBase();
        var actuals = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 500, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 500 + MassDiffDictionary.C13_C12, HeightAverage = 999999,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 500 + 2, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 500 + MassDiffDictionary.C13_C12 * 2, HeightAverage = 999998,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 500 + 3, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3, HeightAverage = 999997,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
        };
        var expects = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 500, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 0, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 500 + MassDiffDictionary.C13_C12, HeightAverage = 999999,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 1, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 500 + 2, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 500 + MassDiffDictionary.C13_C12 * 2, HeightAverage = 999998,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 2, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 500 + 3, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3, HeightAverage = 999997,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 3, Charge = 1 },
            },
        };

        IsotopeEstimator.EstimateIsotopes(actuals, param, iupac);

        foreach ((var actual, var expect) in actuals.Zip(expects)) {
            AreEqual(expect, actual);
        }
    }

    // intensity not decrease
    [TestMethod()]
    public void EstimateIsotopesTest2() {
        var iupac = IupacResourceParser.GetIUPACDatabase();
        var param = new ParameterBase();
        var actuals = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 500, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 500 + MassDiffDictionary.C13_C12, HeightAverage = 900000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 500 + MassDiffDictionary.C13_C12 * 2, HeightAverage = 800000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3, HeightAverage = 800000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3, HeightAverage = 900000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 500 + MassDiffDictionary.C13_C12 * 4, HeightAverage = 700000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
        };
        var expects = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 500, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 0, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 500 + MassDiffDictionary.C13_C12, HeightAverage = 900000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 1, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 500 + MassDiffDictionary.C13_C12 * 2, HeightAverage = 800000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 2, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3, HeightAverage = 800000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3, HeightAverage = 900000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 500 + MassDiffDictionary.C13_C12 * 4, HeightAverage = 700000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
        };

        IsotopeEstimator.EstimateIsotopes(actuals, param, iupac);

        foreach ((var actual, var expect) in actuals.Zip(expects)) {
            AreEqual(expect, actual);
        }
    }

    // intensity not decrease, but IsBrClConsideredForIsotopes = true
    [TestMethod()]
    public void EstimateIsotopesTest3() {
        var iupac = IupacResourceParser.GetIUPACDatabase();
        var param = new ParameterBase { IsBrClConsideredForIsotopes = true };
        var actuals = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 500, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 500 + MassDiffDictionary.C13_C12, HeightAverage = 900000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 500 + MassDiffDictionary.C13_C12 * 2, HeightAverage = 800000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3, HeightAverage = 800000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3, HeightAverage = 900000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 500 + MassDiffDictionary.C13_C12 * 4, HeightAverage = 700000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
        };
        var expects = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 500, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 0, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 500 + MassDiffDictionary.C13_C12, HeightAverage = 900000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 1, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 500 + MassDiffDictionary.C13_C12 * 2, HeightAverage = 800000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 2, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3, HeightAverage = 800000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 3, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3, HeightAverage = 900000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 500 + MassDiffDictionary.C13_C12 * 4, HeightAverage = 700000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 4, Charge = 1 },
            },
        };

        IsotopeEstimator.EstimateIsotopes(actuals, param, iupac);

        foreach ((var actual, var expect) in actuals.Zip(expects)) {
            AreEqual(expect, actual);
        }
    }

    // 2 candidates for same weight number
    [TestMethod()]
    public void EstimateIsotopesTest4() {
        var iupac = IupacResourceParser.GetIUPACDatabase();
        var param = new ParameterBase();
        var actuals = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 500, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 500 + MassDiffDictionary.C13_C12, HeightAverage = 900000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 500 + MassDiffDictionary.C13_C12 * 2, HeightAverage = 800000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3 + param.CentroidMs1Tolerance * 0.001, HeightAverage = 700000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3, HeightAverage = 700000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 500 + MassDiffDictionary.C13_C12 * 4, HeightAverage = 600000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
        };
        var expects = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 500, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 0, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 500 + MassDiffDictionary.C13_C12, HeightAverage = 900000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 1, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 500 + MassDiffDictionary.C13_C12 * 2, HeightAverage = 800000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 2, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3 + param.CentroidMs1Tolerance * 0.001, HeightAverage = 700000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3, HeightAverage = 700000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 3, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 500 + MassDiffDictionary.C13_C12 * 4, HeightAverage = 600000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 4, Charge = 1 },
            },
        };

        IsotopeEstimator.EstimateIsotopes(actuals, param, iupac);

        foreach ((var actual, var expect) in actuals.Zip(expects)) {
            AreEqual(expect, actual);
        }
    }

    // tolerance check (shift +)
    [TestMethod()]
    public void EstimateIsotopesTest5() {
        var iupac = IupacResourceParser.GetIUPACDatabase();
        var param = new ParameterBase();
        var ppm = MolecularFormulaUtility.PpmCalculator(200.0, 200.0 + param.CentroidMs1Tolerance); //based on m/z 400
        var tolerance = (float)MolecularFormulaUtility.ConvertPpmToMassAccuracy(500, ppm);
        var actuals = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 500, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 500 + MassDiffDictionary.C13_C12 + tolerance * 0.99, HeightAverage = 900000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 500 + MassDiffDictionary.C13_C12 * 2 + tolerance * 0.99 * 2, HeightAverage = 800000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3 + tolerance * 0.99 * 3, HeightAverage = 700000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 500 + MassDiffDictionary.C13_C12 * 4 + tolerance * 0.99 * 2, HeightAverage = 600000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 500 + MassDiffDictionary.C13_C12 * 5 + tolerance * 0.979, HeightAverage = 500000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
        };
        var expects = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 500, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 0, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 500 + MassDiffDictionary.C13_C12 + tolerance * 0.99, HeightAverage = 900000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 1, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 500 + MassDiffDictionary.C13_C12 * 2 + tolerance * 0.99 * 2, HeightAverage = 800000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 2, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3 + tolerance * 0.99 * 3, HeightAverage = 700000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 3, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 500 + MassDiffDictionary.C13_C12 * 4 + tolerance * 0.99 * 2, HeightAverage = 600000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 4, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 500 + MassDiffDictionary.C13_C12 * 5 + tolerance * 0.979, HeightAverage = 500000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
        };

        IsotopeEstimator.EstimateIsotopes(actuals, param, iupac);

        foreach ((var actual, var expect) in actuals.Zip(expects)) {
            AreEqual(expect, actual);
        }
    }

    // tolerance check (shift -)
    [TestMethod()]
    public void EstimateIsotopesTest6() {
        var iupac = IupacResourceParser.GetIUPACDatabase();
        var param = new ParameterBase();
        var ppm = MolecularFormulaUtility.PpmCalculator(200.0, 200.0 + param.CentroidMs1Tolerance); //based on m/z 400
        var tolerance = (float)MolecularFormulaUtility.ConvertPpmToMassAccuracy(500, ppm);
        var actuals = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 500, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 500 + MassDiffDictionary.C13_C12 - tolerance * 0.99, HeightAverage = 900000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 500 + MassDiffDictionary.C13_C12 * 2 - tolerance * 0.99 * 2, HeightAverage = 800000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3 - tolerance * 0.99 * 3, HeightAverage = 700000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 500 + MassDiffDictionary.C13_C12 * 4 - tolerance * 0.99 * 2, HeightAverage = 600000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 500 + MassDiffDictionary.C13_C12 * 5 - tolerance * 0.979, HeightAverage = 500000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
        };
        var expects = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 500, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 0, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 500 + MassDiffDictionary.C13_C12 - tolerance * 0.99, HeightAverage = 900000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 1, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 500 + MassDiffDictionary.C13_C12 * 2 - tolerance * 0.99 * 2, HeightAverage = 800000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 2, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3 - tolerance * 0.99 * 3, HeightAverage = 700000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 3, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 500 + MassDiffDictionary.C13_C12 * 4 - tolerance * 0.99 * 2, HeightAverage = 600000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 4, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 500 + MassDiffDictionary.C13_C12 * 5 - tolerance * 0.979, HeightAverage = 500000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
        };

        IsotopeEstimator.EstimateIsotopes(actuals, param, iupac);

        foreach ((var actual, var expect) in actuals.Zip(expects)) {
            AreEqual(expect, actual);
        }
    }

    // mass >= 800
    [TestMethod()]
    public void EstimateIsotopesTest7() {
        var iupac = IupacResourceParser.GetIUPACDatabase();
        var param = new ParameterBase();
        var actuals = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 812, HeightAverage = 1000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 812 + MassDiffDictionary.C13_C12, HeightAverage = 5000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 812 + MassDiffDictionary.C13_C12 * 2, HeightAverage = 25000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 812 + MassDiffDictionary.C13_C12 * 3, HeightAverage = 125000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 812 + MassDiffDictionary.C13_C12 * 4, HeightAverage = 625000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 812 + MassDiffDictionary.C13_C12 * 5, HeightAverage = 3125000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
        };
        var expects = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 812, HeightAverage = 1000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 0, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 812 + MassDiffDictionary.C13_C12, HeightAverage = 5000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 1, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 812 + MassDiffDictionary.C13_C12 * 2, HeightAverage = 25000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 2, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 812 + MassDiffDictionary.C13_C12 * 3, HeightAverage = 125000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 3, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 812 + MassDiffDictionary.C13_C12 * 4, HeightAverage = 625000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 4, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 812 + MassDiffDictionary.C13_C12 * 5, HeightAverage = 3125000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 5, Charge = 1 },
            },
        };

        IsotopeEstimator.EstimateIsotopes(actuals, param, iupac);

        foreach ((var actual, var expect) in actuals.Zip(expects)) {
            AreEqual(expect, actual);
        }
    }

    // missing some isotopes
    [TestMethod()]
    public void EstimateIsotopesTest8() {
        var iupac = IupacResourceParser.GetIUPACDatabase();
        var param = new ParameterBase();
        var actuals = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 500, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 500 + MassDiffDictionary.C13_C12, HeightAverage = 900000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3, HeightAverage = 800000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 500 + MassDiffDictionary.C13_C12 * 5, HeightAverage = 700000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 500 + MassDiffDictionary.C13_C12 * 7, HeightAverage = 600000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 500 + MassDiffDictionary.C13_C12 * 10, HeightAverage = 500000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
        };
        var expects = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 500, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 0, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 500 + MassDiffDictionary.C13_C12, HeightAverage = 900000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 1, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3, HeightAverage = 800000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 500 + MassDiffDictionary.C13_C12 * 5, HeightAverage = 700000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 500 + MassDiffDictionary.C13_C12 * 7, HeightAverage = 600000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 500 + MassDiffDictionary.C13_C12 * 10, HeightAverage = 500000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
        };

        IsotopeEstimator.EstimateIsotopes(actuals, param, iupac);

        foreach ((var actual, var expect) in actuals.Zip(expects)) {
            AreEqual(expect, actual);
        }
    }

    // charge
    [TestMethod()]
    public void EstimateIsotopesTest9() {
        var iupac = IupacResourceParser.GetIUPACDatabase();
        var param = new ParameterBase();
        var actuals = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 500, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 2 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 500 + MassDiffDictionary.C13_C12 / 2, HeightAverage = 900000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 500 + MassDiffDictionary.C13_C12 / 2 * 2, HeightAverage = 800000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 500 + MassDiffDictionary.C13_C12 / 2 * 3, HeightAverage = 700000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 500 + MassDiffDictionary.C13_C12 / 2 * 4, HeightAverage = 600000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 500 + MassDiffDictionary.C13_C12 / 2 * 4 + MassDiffDictionary.C13_C12, HeightAverage = 500000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
        };
        var expects = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 500, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 0, Charge = 2 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 500 + MassDiffDictionary.C13_C12 / 2, HeightAverage = 900000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 1, Charge = 2 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 500 + MassDiffDictionary.C13_C12 / 2 * 2, HeightAverage = 800000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 2, Charge = 2 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 500 + MassDiffDictionary.C13_C12 / 2 * 3, HeightAverage = 700000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 3, Charge = 2 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 500 + MassDiffDictionary.C13_C12 / 2 * 4, HeightAverage = 600000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 4, Charge = 2 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 500 + MassDiffDictionary.C13_C12 / 2 * 4 + MassDiffDictionary.C13_C12, HeightAverage = 500000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
        };

        IsotopeEstimator.EstimateIsotopes(actuals, param, iupac);

        foreach ((var actual, var expect) in actuals.Zip(expects)) {
            AreEqual(expect, actual);
        }
    }

    // trace isotopes
    [TestMethod()]
    public void EstimateIsotopesTest10() {
        var iupac = IupacResourceParser.GetIUPACDatabase();
        var param = new ParameterBase();
        var actuals = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 500, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 500 + MassDiffDictionary.C13_C12, HeightAverage = 900000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 500 + MassDiffDictionary.C13_C12 * 2, HeightAverage = 800000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3, HeightAverage = 700000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 500 + MassDiffDictionary.C13_C12 * 4, HeightAverage = 600000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 500 + MassDiffDictionary.C13_C12 * 5, HeightAverage = 500000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 7, MassCenter = 500 + MassDiffDictionary.C13_C12 * 6, HeightAverage = 490000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 8, MassCenter = 500 + MassDiffDictionary.C13_C12 * 7, HeightAverage = 480000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 9, MassCenter = 500 + MassDiffDictionary.C13_C12 * 8, HeightAverage = 470000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 10, MassCenter = 500 + MassDiffDictionary.C13_C12 * 9, HeightAverage = 460000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 11, MassCenter = 500 + MassDiffDictionary.C13_C12 * 10, HeightAverage = 450000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 12, MassCenter = 500 + MassDiffDictionary.C13_C12 * 11, HeightAverage = 440000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 13, MassCenter = 500 + MassDiffDictionary.C13_C12 * 12, HeightAverage = 430000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 14, MassCenter = 500 + MassDiffDictionary.C13_C12 * 13, HeightAverage = 420000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 15, MassCenter = 500 + MassDiffDictionary.C13_C12 * 14, HeightAverage = 410000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 16, MassCenter = 500 + MassDiffDictionary.C13_C12 * 15, HeightAverage = 400000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            // new AlignmentSpotProperty {
            //     AlignmentID = 17, MassCenter = 500 + MassDiffDictionary.C13_C12 * 16, HeightAverage = 390000,
            //     PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            // },
        };
        var expects = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 500, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 0, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 500 + MassDiffDictionary.C13_C12, HeightAverage = 900000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 1, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 500 + MassDiffDictionary.C13_C12 * 2, HeightAverage = 800000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 2, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3, HeightAverage = 700000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 3, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 500 + MassDiffDictionary.C13_C12 * 4, HeightAverage = 600000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 4, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 500 + MassDiffDictionary.C13_C12 * 5, HeightAverage = 500000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 5, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 7, MassCenter = 500 + MassDiffDictionary.C13_C12 * 6, HeightAverage = 490000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 6, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 8, MassCenter = 500 + MassDiffDictionary.C13_C12 * 7, HeightAverage = 480000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 7, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 9, MassCenter = 500 + MassDiffDictionary.C13_C12 * 8, HeightAverage = 470000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 8, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 10, MassCenter = 500 + MassDiffDictionary.C13_C12 * 9, HeightAverage = 460000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 9, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 11, MassCenter = 500 + MassDiffDictionary.C13_C12 * 10, HeightAverage = 450000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 10, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 12, MassCenter = 500 + MassDiffDictionary.C13_C12 * 11, HeightAverage = 440000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 11, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 13, MassCenter = 500 + MassDiffDictionary.C13_C12 * 12, HeightAverage = 430000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 12, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 14, MassCenter = 500 + MassDiffDictionary.C13_C12 * 13, HeightAverage = 420000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 13, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 15, MassCenter = 500 + MassDiffDictionary.C13_C12 * 14, HeightAverage = 410000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 14, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 16, MassCenter = 500 + MassDiffDictionary.C13_C12 * 15, HeightAverage = 400000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 15, Charge = 1 },
            },
            // new AlignmentSpotProperty {
            //     AlignmentID = 17, MassCenter = 500 + MassDiffDictionary.C13_C12 * 16, HeightAverage = 390000,
            //     PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 16, Charge = 1 },
            // },
        };

        IsotopeEstimator.EstimateIsotopes(actuals, param, iupac);

        foreach ((var actual, var expect) in actuals.Zip(expects)) {
            AreEqual(expect, actual);
        }
    }

    // mass >= 800 and IsBrClConsideredForIsotopes
    [TestMethod()]
    public void EstimateIsotopesTest11() {
        var iupac = IupacResourceParser.GetIUPACDatabase();
        var param = new ParameterBase() { IsBrClConsideredForIsotopes = true };
        var actuals = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 812, HeightAverage = 1000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 812 + MassDiffDictionary.C13_C12, HeightAverage = 6000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 812 + MassDiffDictionary.C13_C12 * 2, HeightAverage = 25000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 812 + MassDiffDictionary.C13_C12 * 3, HeightAverage = 125000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 812 + MassDiffDictionary.C13_C12 * 4, HeightAverage = 625000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 812 + MassDiffDictionary.C13_C12 * 5, HeightAverage = 3125000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
        };
        var expects = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 812, HeightAverage = 1000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 0, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 812 + MassDiffDictionary.C13_C12, HeightAverage = 6000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 812 + MassDiffDictionary.C13_C12 * 2, HeightAverage = 25000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 812 + MassDiffDictionary.C13_C12 * 3, HeightAverage = 125000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 812 + MassDiffDictionary.C13_C12 * 4, HeightAverage = 625000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 812 + MassDiffDictionary.C13_C12 * 5, HeightAverage = 3125000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
        };

        IsotopeEstimator.EstimateIsotopes(actuals, param, iupac);

        foreach ((var actual, var expect) in actuals.Zip(expects)) {
            AreEqual(expect, actual);
        }
    }

    // missing some isotopes and IsBrClConsideredForIsotopes
    [TestMethod()]
    public void EstimateIsotopesTest12() {
        var iupac = IupacResourceParser.GetIUPACDatabase();
        var param = new ParameterBase() { IsBrClConsideredForIsotopes = true };
        var actuals = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 500, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 500 + MassDiffDictionary.C13_C12, HeightAverage = 900000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3, HeightAverage = 800000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 500 + MassDiffDictionary.C13_C12 * 5, HeightAverage = 700000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 500 + MassDiffDictionary.C13_C12 * 7, HeightAverage = 600000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 500 + MassDiffDictionary.C13_C12 * 10, HeightAverage = 500000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
        };
        var expects = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 500, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 0, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 500 + MassDiffDictionary.C13_C12, HeightAverage = 900000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 1, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3, HeightAverage = 800000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 3, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 500 + MassDiffDictionary.C13_C12 * 5, HeightAverage = 700000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 5, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 500 + MassDiffDictionary.C13_C12 * 7, HeightAverage = 600000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 7, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 500 + MassDiffDictionary.C13_C12 * 10, HeightAverage = 500000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
        };

        IsotopeEstimator.EstimateIsotopes(actuals, param, iupac);

        foreach ((var actual, var expect) in actuals.Zip(expects)) {
            AreEqual(expect, actual);
        }
    }

    // mass >= 800 and m/z < 800
    [TestMethod()]
    public void EstimateIsotopesTest13() {
        var iupac = IupacResourceParser.GetIUPACDatabase();
        var param = new ParameterBase();
        var actuals = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 406, HeightAverage = 1000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 2 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 406 + MassDiffDictionary.C13_C12 / 2, HeightAverage = 5000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 406 + MassDiffDictionary.C13_C12 / 2 * 2, HeightAverage = 25000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 406 + MassDiffDictionary.C13_C12 / 2 * 3, HeightAverage = 125000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 406 + MassDiffDictionary.C13_C12 / 2 * 4, HeightAverage = 625000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 406 + MassDiffDictionary.C13_C12 / 2 * 5, HeightAverage = 3125000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
        };
        var expects = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 406, HeightAverage = 1000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 0, Charge = 2 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 406 + MassDiffDictionary.C13_C12 / 2, HeightAverage = 5000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 1, Charge = 2 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 406 + MassDiffDictionary.C13_C12 / 2 * 2, HeightAverage = 25000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 2, Charge = 2 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 406 + MassDiffDictionary.C13_C12 / 2 * 3, HeightAverage = 125000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 3, Charge = 2 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 406 + MassDiffDictionary.C13_C12 / 2 * 4, HeightAverage = 625000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 4, Charge = 2 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 406 + MassDiffDictionary.C13_C12 / 2 * 5, HeightAverage = 3125000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 5, Charge = 2 },
            },
        };

        IsotopeEstimator.EstimateIsotopes(actuals, param, iupac);

        foreach ((var actual, var expect) in actuals.Zip(expects)) {
            AreEqual(expect, actual);
        }
    }

    // tolerance test
    [TestMethod()]
    public void EstimateIsotopesTest14() {
        var iupac = IupacResourceParser.GetIUPACDatabase();
        var param = new ParameterBase() { CentroidMs1Tolerance = 0.05f };
        var ppm = MolecularFormulaUtility.PpmCalculator(200.0, 200.0 + param.CentroidMs1Tolerance); //based on m/z 400
        var tolerance = (float)MolecularFormulaUtility.ConvertPpmToMassAccuracy(500, ppm);
        var actuals = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 500, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 500 + MassDiffDictionary.C13_C12 + tolerance * 0.99, HeightAverage = 900000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 500 + MassDiffDictionary.C13_C12 * 2 + tolerance * 0.99 * 2, HeightAverage = 800000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3 + tolerance * 0.99 * 3, HeightAverage = 700000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 500 + MassDiffDictionary.C13_C12 * 4 + tolerance * 0.99 * 2, HeightAverage = 600000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 500 + MassDiffDictionary.C13_C12 * 5 + tolerance * 0.979, HeightAverage = 500000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
        };
        var expects = new List<AlignmentSpotProperty> {
            new AlignmentSpotProperty {
                AlignmentID = 1, MassCenter = 500, HeightAverage = 1000000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 0, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 2, MassCenter = 500 + MassDiffDictionary.C13_C12 + tolerance * 0.99, HeightAverage = 900000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 1, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 3, MassCenter = 500 + MassDiffDictionary.C13_C12 * 2 + tolerance * 0.99 * 2, HeightAverage = 800000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 2, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 4, MassCenter = 500 + MassDiffDictionary.C13_C12 * 3 + tolerance * 0.99 * 3, HeightAverage = 700000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 3, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 5, MassCenter = 500 + MassDiffDictionary.C13_C12 * 4 + tolerance * 0.99 * 2, HeightAverage = 600000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 1, IsotopeWeightNumber = 4, Charge = 1 },
            },
            new AlignmentSpotProperty {
                AlignmentID = 6, MassCenter = 500 + MassDiffDictionary.C13_C12 * 5 + tolerance * 0.979, HeightAverage = 500000,
                PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = 0 },
            },
        };

        IsotopeEstimator.EstimateIsotopes(actuals, param, iupac);

        foreach ((var actual, var expect) in actuals.Zip(expects)) {
            AreEqual(expect, actual);
        }
    }

    // IsBrClConsideredForIsotopes: an M + 1 much stronger than M is not its isotope
    [TestMethod()]
    public void EstimateIsotopes_BrCl_StrongerOddPositionIsRejected() {
        var iupac = IupacResourceParser.GetIUPACDatabase();
        var param = new ParameterBase() { IsBrClConsideredForIsotopes = true };
        var actuals = Spots(500, (0, 100), (MassDiffDictionary.C13_C12, 2000), (MassDiffDictionary.C13_C12 * 2, 200));

        IsotopeEstimator.EstimateIsotopes(actuals, param, iupac);

        AssertIsotope(actuals[0], parentId: 1, weight: 0);
        AssertNotIsotope(actuals[1]);
        AssertNotIsotope(actuals[2]);
    }

    // IsBrClConsideredForIsotopes: a chlorine pattern, M + 2 stronger than M + 1, is kept
    [TestMethod()]
    public void EstimateIsotopes_BrCl_ChlorinePatternIsAccepted() {
        var iupac = IupacResourceParser.GetIUPACDatabase();
        var param = new ParameterBase() { IsBrClConsideredForIsotopes = true };
        var actuals = Spots(500, (0, 1000000), (MassDiffDictionary.C13_C12, 200000), (MassDiffDictionary.C13_C12 * 2, 320000), (MassDiffDictionary.C13_C12 * 3, 60000));

        IsotopeEstimator.EstimateIsotopes(actuals, param, iupac);

        AssertIsotope(actuals[1], parentId: 1, weight: 1);
        AssertIsotope(actuals[2], parentId: 1, weight: 2);
        AssertIsotope(actuals[3], parentId: 1, weight: 3);
    }

    // IsBrClConsideredForIsotopes: a dibromine pattern without M + 1, M : M + 2 : M + 4 = 1 : 2 : 1, is kept
    [TestMethod()]
    public void EstimateIsotopes_BrCl_DibrominePatternIsAccepted() {
        var iupac = IupacResourceParser.GetIUPACDatabase();
        var param = new ParameterBase() { IsBrClConsideredForIsotopes = true };
        var actuals = Spots(500, (0, 500000), (MassDiffDictionary.C13_C12 * 2, 1000000), (MassDiffDictionary.C13_C12 * 4, 500000));

        IsotopeEstimator.EstimateIsotopes(actuals, param, iupac);

        AssertIsotope(actuals[1], parentId: 1, weight: 2);
        AssertIsotope(actuals[2], parentId: 1, weight: 4);
    }

    // IsBrClConsideredForIsotopes: an M + 2 more than MaxClBrIsotopeStepRatio times M is not its isotope
    [TestMethod()]
    public void EstimateIsotopes_BrCl_EvenPositionAboveRatioIsRejected() {
        var iupac = IupacResourceParser.GetIUPACDatabase();
        var param = new ParameterBase() { IsBrClConsideredForIsotopes = true };
        var actuals = Spots(500, (0, 100000), (MassDiffDictionary.C13_C12, 20000), (MassDiffDictionary.C13_C12 * 2, 1000000));

        IsotopeEstimator.EstimateIsotopes(actuals, param, iupac);

        AssertIsotope(actuals[1], parentId: 1, weight: 1);
        AssertNotIsotope(actuals[2]);
    }

    // IsBrClConsideredForIsotopes: the same bounds apply to spectrum peaks
    [TestMethod()]
    public void EstimateIsotopes_SpectrumPeaks_BrCl_StrongerOddPositionIsRejected() {
        var iupac = IupacResourceParser.GetIUPACDatabase();
        var param = new ParameterBase() { IsBrClConsideredForIsotopes = true };
        var peaks = new List<SpectrumPeak> {
            new SpectrumPeak { Mass = 300, Intensity = 100 },
            new SpectrumPeak { Mass = 300 + MassDiffDictionary.C13_C12, Intensity = 2000 },
            new SpectrumPeak { Mass = 300 + MassDiffDictionary.C13_C12 * 2, Intensity = 200 },
        };

        IsotopeEstimator.EstimateIsotopes(peaks, param, iupac, 0.01);

        Assert.AreEqual(0, peaks[1].IsotopeWeightNumber);
        Assert.AreEqual(1, peaks[1].IsotopeParentPeakID);
        Assert.AreEqual(1, peaks[2].IsotopeWeightNumber);
        Assert.AreEqual(1, peaks[2].IsotopeParentPeakID);
    }

    // The peaks of one file. Heights of M, M + 1, M + 2, ... and up to which M + n they are isotopes of the first.
    // At 961 Da M + 1 is expected to be about 0.74 times M and M + 2 about 0.37 times M + 1; at 2002 Da 1.6 times M and
    // 0.8 times M + 1.
    [DataTestMethod()]
    [DataRow(960.89, false, new[] { 100d, 74d, 27d, }, 2, DisplayName = "the expected pattern")]
    [DataRow(960.89, false, new[] { 100d, 140d, 60d, }, 2, DisplayName = "M + 1 twice as high as expected")]
    [DataRow(960.89, false, new[] { 100d, 480d, 300d, }, 0, DisplayName = "an ion 1 Da above, 4.8 times as high")]
    [DataRow(960.89, false, new[] { 100d, 74d, 230d, 170d, }, 1, DisplayName = "an ion 2 Da above, 2.3 times as high")]
    [DataRow(2002.0, false, new[] { 100d, 160d, 130d, }, 2, DisplayName = "a heavy ion with a higher M + 1")]
    [DataRow(2002.0, false, new[] { 100d, 400d, 320d, }, 0, DisplayName = "a heavy ion, M + 1 far higher than expected")]
    [DataRow(960.89, true, new[] { 100d, 74d, 230d, 150d, }, 3, DisplayName = "Cl and Br considered, M + 2 of two Br")]
    [DataRow(960.89, true, new[] { 100d, 100d, 450d, }, 1, DisplayName = "Cl and Br considered, M + 2 too high for them")]
    [DataRow(960.89, true, new[] { 100d, 480d, 300d, }, 0, DisplayName = "Cl and Br considered, an odd position is still 13C")]
    public void Process_PeaksAbove800Da_HeightLimit(double mass, bool isBrClConsidered, double[] heights, int lastIsotope) {
        var param = new ParameterBase() { IsBrClConsideredForIsotopes = isBrClConsidered };
        var peaks = heights.Select((h, i) => new ChromatogramPeakFeature(new BaseChromatogramPeakFeature {
            Mass = mass + MassDiffDictionary.C13_C12 * i, PeakHeightTop = h, ChromXsTop = new ChromXs(5d),
        }) { PeakID = i, }).ToList();

        IsotopeEstimator.Process(peaks, param, IupacResourceParser.GetIUPACDatabase());

        for (int i = 0; i < heights.Length; i++) {
            var isIsotope = i <= lastIsotope;
            var parent = isIsotope ? 0 : lastIsotope + 1;
            Assert.AreEqual(i - parent, peaks[i].PeakCharacter.IsotopeWeightNumber, $"IsotopeWeightNumber of peak {i}");
            Assert.AreEqual(parent, peaks[i].PeakCharacter.IsotopeParentPeakID, $"IsotopeParentPeakID of peak {i}");
        }
    }

    static List<AlignmentSpotProperty> Spots(double mass, params (double Offset, double Height)[] spots) {
        return spots.Select((s, i) => new AlignmentSpotProperty {
            AlignmentID = i + 1, MassCenter = mass + s.Offset, HeightAverage = (float)s.Height,
            PeakCharacter = new IonFeatureCharacter { IsotopeParentPeakID = 0, IsotopeWeightNumber = 0, Charge = i == 0 ? 1 : 0 },
        }).ToList();
    }

    static void AssertIsotope(AlignmentSpotProperty spot, int parentId, int weight) {
        Assert.AreEqual(parentId, spot.PeakCharacter.IsotopeParentPeakID, $"IsotopeParentPeakID of spot {spot.AlignmentID}");
        Assert.AreEqual(weight, spot.PeakCharacter.IsotopeWeightNumber, $"IsotopeWeightNumber of spot {spot.AlignmentID}");
    }

    static void AssertNotIsotope(AlignmentSpotProperty spot) {
        Assert.AreEqual(0, spot.PeakCharacter.IsotopeParentPeakID, $"IsotopeParentPeakID of spot {spot.AlignmentID}");
        Assert.AreEqual(0, spot.PeakCharacter.IsotopeWeightNumber, $"IsotopeWeightNumber of spot {spot.AlignmentID}");
        Assert.AreEqual(0, spot.PeakCharacter.Charge, $"Charge of spot {spot.AlignmentID}");
    }

    void AreEqual(AlignmentSpotProperty expect, AlignmentSpotProperty actual) {
        Assert.AreEqual(expect.AlignmentID, actual.AlignmentID,
                        $"Error AlignmentID | expect {expect.AlignmentID}, actual {actual.AlignmentID}");
        Assert.AreEqual(expect.MassCenter, actual.MassCenter,
                        $"Error MassCenter | expect {expect.AlignmentID}, actual {actual.AlignmentID}");
        Assert.AreEqual(expect.HeightAverage, actual.HeightAverage,
                        $"Error HeightAverage | expect {expect.AlignmentID}, actual {actual.AlignmentID}");
        Assert.AreEqual(expect.PeakCharacter.IsotopeParentPeakID, actual.PeakCharacter.IsotopeParentPeakID,
                        $"Error IsotopeParentPeakID | expect {expect.AlignmentID}, actual {actual.AlignmentID}");
        Assert.AreEqual(expect.PeakCharacter.IsotopeWeightNumber, actual.PeakCharacter.IsotopeWeightNumber,
                        $"Error IsotopeWeightNumber | expect {expect.AlignmentID}, actual {actual.AlignmentID}");
        Assert.AreEqual(expect.PeakCharacter.Charge, actual.PeakCharacter.Charge,
                        $"Error Charge | expect {expect.AlignmentID}, actual {actual.AlignmentID}");
    }

    /// <summary>The binomial ratios of the 13C of an alkane. The hydrogens add about 2 % to M + 1 and 4 % to M + 2.</summary>
    [DataTestMethod]
    [DataRow(882d, 1, 63 * 0.010816)]
    [DataRow(882d, 2, 63 * 62 / 2 * 0.010816 * 0.010816)]
    [DataRow(310d, 1, 22 * 0.010816)]
    public void GetExpectedIsotopeRatioTest(double mass, int number, double expected) {
        Assert.AreEqual(expected, IsotopeEstimator.GetExpectedIsotopeRatio(mass, number, IupacResourceParser.GetIUPACDatabase()), expected * 0.05);
    }
}