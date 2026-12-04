using CompMs.MsdialCore.DataObj;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;

namespace CompMs.MsdialCore.Algorithm.MassCalibration.Tests;

[TestClass]
public class MassRecalibrationOutcomeTests
{
    [TestMethod]
    public void Describe_EndsWithOneFullStopThoughTheReasonsEndWithTheirOwn() {
        var refused = MassCalibrationDecision.Decide(Array.Empty<MassCalibrationPoint>(), 100d);
        StringAssert.EndsWith(refused.Reason, ".");
        var file = new AnalysisFileBean { AnalysisFileId = 0, AnalysisFileName = "file0", };

        var text = new MassRecalibrationOutcome(file, new List<AnnotationCalibrant>(), refused, refused, null).Describe();

        StringAssert.StartsWith(text, "MS1 do not apply: ");
        StringAssert.Contains(text, "background; MS2 do not apply: ");
        StringAssert.EndsWith(text, "background.");
    }
}
