using CompMs.App.MsdialConsole.Parser;
using CompMs.Common.Enum;
using CompMs.MsdialCore.DataObj;
using CompMs.MsdialCore.Parameter;
using CompMs.MsdialDimsCore.DataObj;
using CompMs.MsdialDimsCore.Parameter;
using CompMs.MsdialGcMsApi.DataObj;
using CompMs.MsdialGcMsApi.Parameter;
using CompMs.MsdialImmsCore.DataObj;
using CompMs.MsdialImmsCore.Parameter;
using CompMs.MsdialLcImMsApi.DataObj;
using CompMs.MsdialLcImMsApi.Parameter;
using CompMs.MsdialLcMsApi.DataObj;
using CompMs.MsdialLcmsApi.Parameter;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Threading.Tasks;

namespace MsdialCoreTestAppTests.Parser;

[TestClass]
public class BinaryMethodFileTests
{
    [TestMethod]
    public async Task ProcessingReadersAcceptTheGuiSaveFormatForEachMode() {
        await AssertImport(
            new MsdialLcmsDataStorage { MsdialLcmsParameter = new MsdialLcmsParameter {
                MinimumAmplitude = 1234,
                MassRecalibrationParam = new MassRecalibrationParameter { IsEnabled = true, SearchPpm = 19 },
            } },
            path => {
                var parameter = ConfigParser.ReadForLcmsParameter(path, out var unusableKeys);
                Assert.AreEqual(0, unusableKeys.Count);
                Assert.IsFalse(ConfigParser.ReadAlignmentLightMode(path));
                Assert.IsTrue(parameter.MassRecalibrationParam.IsEnabled);
                Assert.AreEqual(19d, parameter.MassRecalibrationParam.SearchPpm);
                return parameter;
            });
        await AssertImport(new MsdialGcmsDataStorage { MsdialGcmsParameter = new MsdialGcmsParameter { MinimumAmplitude = 1234 } }, ConfigParser.ReadForGcms);
        await AssertImport(new MsdialLcImMsDataStorage { MsdialLcImMsParameter = new MsdialLcImMsParameter { MinimumAmplitude = 1234 } }, ConfigParser.ReadForLcImMsParameter);
        await AssertImport(new MsdialImmsDataStorage { MsdialImmsParameter = new MsdialImmsParameter { MinimumAmplitude = 1234 } }, ConfigParser.ReadForImmsParameter);
        await AssertImport(new MsdialDimsDataStorage { MsdialDimsParameter = new MsdialDimsParameter { MinimumAmplitude = 1234 } }, ConfigParser.ReadForDimsParameter);
    }

    [TestMethod]
    public async Task ModeMismatchIsRejectedAfterReadingACompatibleBinaryLayout() {
        var path = NewPath();
        try {
            using (var stream = File.Create(path)) {
                await new MsdialLcmsDataStorage { MsdialLcmsParameter = new MsdialLcmsParameter() }.SaveParameterAsync(stream);
            }
            var error = Assert.ThrowsException<InvalidDataException>(() => ConfigParser.ReadForLcImMsParameter(path));
            StringAssert.Contains(error.Message, MachineCategory.LCMS.ToString());
            StringAssert.Contains(error.Message, MachineCategory.LCIMMS.ToString());
        }
        finally {
            File.Delete(path);
        }
    }

    private static async Task AssertImport<T>(IMsdialDataStorage<T> storage, Func<string, T> read) where T : ParameterBase {
        var path = NewPath();
        try {
            using (var stream = File.Create(path)) {
                await storage.SaveParameterAsync(stream);
            }
            var loaded = read(path);
            Assert.AreEqual(1234d, loaded.MinimumAmplitude);
            Assert.AreEqual(storage.Parameter.MachineCategory, loaded.MachineCategory);
        }
        finally {
            File.Delete(path);
        }
    }

    private static string NewPath() => Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".MDPARAMETER");
}
