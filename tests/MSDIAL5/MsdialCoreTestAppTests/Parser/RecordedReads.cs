using CompMs.App.MsdialConsole.Parser;
using CompMs.MsdialDimsCore.Parameter;
using CompMs.MsdialGcMsApi.Parameter;
using CompMs.MsdialImmsCore.Parameter;
using CompMs.MsdialLcImMsApi.Parameter;
using CompMs.MsdialLcmsApi.Parameter;
using System;
using System.Collections.Generic;

namespace MsdialCoreTestAppTests.Parser;

/// <summary>
/// Read a method file as a processing command does, and write its key record beside it.
/// </summary>
/// <remarks>
/// The readers fill the record and never write it. These write it as a run does, and also when the
/// reader refuses the file, so a test can read the record of every reading it makes.
/// </remarks>
internal static class RecordedReads
{
    public static MsdialGcmsParameter Gcms(string methodFile) =>
        Read(record => ConfigParser.ReadForGcms(methodFile, record));

    public static MsdialLcmsParameter Lcms(string methodFile) =>
        Read(record => ConfigParser.ReadForLcmsParameter(methodFile, out _, out _, record));

    public static MsdialLcmsParameter Lcms(string methodFile, out IReadOnlyList<string> unusableKeys) {
        IReadOnlyList<string> unusable = Array.Empty<string>();
        var parameter = Read(record => ConfigParser.ReadForLcmsParameter(methodFile, out unusable, out _, record));
        unusableKeys = unusable;
        return parameter;
    }

    public static MsdialDimsParameter Dims(string methodFile) =>
        Read(record => ConfigParser.ReadForDimsParameter(methodFile, out _, record));

    public static MsdialImmsParameter Imms(string methodFile) =>
        Read(record => ConfigParser.ReadForImmsParameter(methodFile, record));

    public static MsdialLcImMsParameter LcImMs(string methodFile) =>
        Read(record => ConfigParser.ReadForLcImMsParameter(methodFile, record));

    private static T Read<T>(Func<MethodFileKeyRecord, T> read) {
        var record = MethodFileKeyRecord.ForRun();
        try {
            return read(record);
        }
        finally {
            record.Write();
        }
    }
}
