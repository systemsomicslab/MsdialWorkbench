using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CompMs.MsdialCore.Parameter.Tests;

[TestClass]
public class IsotopeTrackingBaseParameterTests
{
    [TestMethod]
    [DataRow(0, false, 0, DisplayName = "the values of a new project")]
    [DataRow(2, false, 99, DisplayName = "a fully labelled reference that is not used")]
    [DataRow(2, true, 0, DisplayName = "two references")]
    public void ReferencesThatAreTwoOfTheFilesHaveNoProblem(int unlabelled, bool hasFullyLabelled, int fullyLabelled) {
        var parameter = Parameter(unlabelled, hasFullyLabelled, fullyLabelled);

        Assert.IsNull(parameter.Problem());
        Assert.IsNull(parameter.Problem(3));
    }

    [TestMethod]
    public void AnIdThatIsNoFileIsNamedWithTheIdsThereAre() {
        var unlabelled = Parameter(3, false, 0);
        Assert.IsNull(unlabelled.Problem());
        Assert.AreEqual("Isotope label tracking: the non-labeled reference ID, 3, is not the ID of an analysis file (0 to 2).", unlabelled.Problem(3));

        var fullyLabelled = Parameter(0, true, -1);
        Assert.AreEqual("Isotope label tracking: the fully labeled reference ID, -1, is not the ID of an analysis file.", fullyLabelled.Problem());
    }

    [TestMethod]
    public void TheTwoReferencesMustDiffer() {
        StringAssert.Contains(Parameter(1, true, 1).Problem(), "must be another file");
    }

    [TestMethod]
    [DataRow(-1)]
    [DataRow(9)]
    public void ALabelThatIsNotInTheListIsNamedWithTheOnesThatAre(int label) {
        var parameter = Parameter(0, false, 0);
        parameter.IsotopeTrackingDictionary.SelectedID = label;

        StringAssert.Contains(parameter.Problem(), $"{label} is not the ID of a label. The IDs are 0 (13C), 1 (15N), 2 (34S), 3 (18O), ");
        StringAssert.EndsWith(parameter.Problem(), ", 8 (Deuterium).");
    }

    [TestMethod]
    public void AnAlignmentOfReferenceMatchedPeaksOnlyIsAProblemOnlyWhileLabelsAreTracked() {
        var parameter = new ParameterBase { IsotopeTrackingBaseParam = Parameter(0, false, 0), };
        Assert.IsNull(parameter.IsotopeTrackingProblem(3));
        parameter.NonLabeledReferenceID = 3;
        StringAssert.Contains(parameter.IsotopeTrackingProblem(3), "is not the ID of an analysis file (0 to 2)");
        parameter.AlignmentBaseParam.UseRefMatchedPeaksOnly = true;
        StringAssert.Contains(parameter.IsotopeTrackingProblem(3), "reference-matched peaks only");
        parameter.TrackingIsotopeLabels = false;
        Assert.IsNull(parameter.IsotopeTrackingProblem(3));
    }

    private static IsotopeTrackingBaseParameter Parameter(int unlabelled, bool hasFullyLabelled, int fullyLabelled) => new() {
        TrackingIsotopeLabels = true,
        NonLabeledReferenceID = unlabelled,
        SetFullyLabeledReferenceFile = hasFullyLabelled,
        FullyLabeledReferenceID = fullyLabelled,
    };
}
