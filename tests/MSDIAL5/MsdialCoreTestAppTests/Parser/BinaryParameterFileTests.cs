using CompMs.App.MsdialConsole.Parser;
using CompMs.Common.Enum;
using CompMs.Common.Parameter;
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
public class BinaryParameterFileTests
{
    [TestMethod]
    public async Task ProcessingReadersAcceptTheGuiSaveFormatForEachMode() {
        await AssertImport(
            new MsdialLcmsDataStorage { MsdialLcmsParameter = new MsdialLcmsParameter {
                MinimumAmplitude = 1234,
                AlignmentReferenceFileID = 8,
                MassRecalibrationParam = new MassRecalibrationParameter { IsEnabled = true, SearchPpm = 19 },
            } },
            path => {
                var parameter = ConfigParser.ReadForLcmsParameter(path, out var unusableKeys, out var textMethodFile);
                Assert.AreEqual(0, unusableKeys.Count);
                Assert.IsNull(textMethodFile);
                Assert.IsFalse(ConfigParser.ReadAlignmentLightMode(textMethodFile));
                Assert.AreEqual(0, parameter.AlignmentReferenceFileID);
                Assert.IsTrue(parameter.MassRecalibrationParam.IsEnabled);
                Assert.AreEqual(19d, parameter.MassRecalibrationParam.SearchPpm);
                return parameter;
            });
        var gcms = new MsdialGcmsParameter {
            MinimumAmplitude = 1234, MspFilePath = "original-library.msp",
            RiDictionaryFilePath = "original-ri-map.txt", RetentionType = RetentionType.RI, AlignmentIndexType = AlignmentIndexType.RI,
        };
        gcms.MspSearchParam.TotalScoreCutoff = .99f;
        await AssertImport(new MsdialGcmsDataStorage { MsdialGcmsParameter = gcms }, path => {
            var parameter = ConfigParser.ReadForGcms(path);
            Assert.AreEqual(string.Empty, parameter.MspFilePath);
            Assert.AreEqual(new MsdialGcmsParameter().MspSearchParam.TotalScoreCutoff, parameter.MspSearchParam.TotalScoreCutoff);
            Assert.AreEqual(string.Empty, parameter.RiDictionaryFilePath);
            Assert.AreEqual(RetentionType.RT, parameter.RetentionType);
            Assert.AreEqual(AlignmentIndexType.RT, parameter.AlignmentIndexType);
            return parameter;
        });
        var lcimms = new MsdialLcImMsParameter { MinimumAmplitude = 1234, IsAllCalibrantDataImported = true };
        lcimms.FileID2CcsCoefficients.Add(0, new CoefficientsForCcsCalculation());
        await AssertImport(new MsdialLcImMsDataStorage { MsdialLcImMsParameter = lcimms }, path => {
            var parameter = ConfigParser.ReadForLcImMsParameter(path);
            Assert.IsFalse(parameter.IsAllCalibrantDataImported);
            Assert.AreEqual(0, parameter.FileID2CcsCoefficients.Count);
            return parameter;
        });
        var imms = new MsdialImmsParameter { MinimumAmplitude = 1234, IsAllCalibrantDataImported = true };
        imms.FileID2CcsCoefficients.Add(0, new CoefficientsForCcsCalculation());
        await AssertImport(new MsdialImmsDataStorage { MsdialImmsParameter = imms }, path => {
            var parameter = ConfigParser.ReadForImmsParameter(path);
            Assert.IsFalse(parameter.IsAllCalibrantDataImported);
            Assert.AreEqual(0, parameter.FileID2CcsCoefficients.Count);
            return parameter;
        });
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
            Assert.IsTrue(loaded.IsExportedAsMzTabM, "Binary imports retain the Console's previous always-on export; text methods can opt out.");
            Assert.AreEqual(1234d, loaded.MinimumAmplitude);
            Assert.AreEqual(storage.Parameter.MachineCategory, loaded.MachineCategory);
        }
        finally {
            File.Delete(path);
        }
    }

    private static string NewPath() => Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".MDPARAMETER");
}
