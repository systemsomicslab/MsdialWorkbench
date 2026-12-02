using CompMs.Common.Enum;
using CompMs.Common.MessagePack;
using CompMs.MsdialCore.Parameter;
using System;
using System.IO;

namespace CompMs.MsdialIntegrate.Parser
{
    internal static class BinaryAnalysisParameterFile
    {
        internal const string Extension = ".mdparameter";

        internal static bool HasExtension(string path) =>
            string.Equals(Path.GetExtension(path), Extension, StringComparison.OrdinalIgnoreCase);

        internal static T Read<T>(string path) where T : ParameterBase, new() {
            using (var stream = File.OpenRead(path)) {
                var parameter = MessagePackDefaultHandler.LoadFromStream<T>(stream);
                return RequireMode(parameter, new T().MachineCategory);
            }
        }

        internal static T RequireMode<T>(T parameter, MachineCategory expected) where T : ParameterBase {
            if (parameter is null) {
                throw new InvalidDataException("The parameter file contains no analysis settings.");
            }
            if (parameter.MachineCategory != expected) {
                throw new InvalidDataException($"The parameter file is for {parameter.MachineCategory}. This analysis uses {expected}.");
            }
            return parameter;
        }
    }
}
