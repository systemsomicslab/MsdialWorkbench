using CompMs.App.Msdial.Model.DataObj;
using CompMs.App.Msdial.Model.Setting;
using CompMs.Common.DataObj.Result;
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
using Reactive.Bindings.Notifiers;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace CompMs.App.Msdial.ViewModel.Setting.Tests;

/// <summary>The method settings of a new project of each kind, and the stored parameter as a list of its fields.</summary>
internal static class BasicSettingTestProject
{
    public static MethodSettingModel Create(MachineCategory category, TargetOmics omics = TargetOmics.Metabolomics, ProcessOption option = ProcessOption.All, Action<ParameterBase>? prepare = null) {
        var files = new List<AnalysisFileBean>
        {
            new() { AnalysisFileId = 0, AnalysisFileName = "sample", AnalysisFileClass = "1" },
            new() { AnalysisFileId = 1, AnalysisFileName = "second sample", AnalysisFileClass = "1" },
        };
        IMsdialDataStorage<ParameterBase> storage = category switch
        {
            MachineCategory.LCMS => new MsdialLcmsDataStorage { AnalysisFiles = files, MsdialLcmsParameter = new MsdialLcmsParameter() },
            MachineCategory.LCIMMS => new MsdialLcImMsDataStorage { AnalysisFiles = files, MsdialLcImMsParameter = new MsdialLcImMsParameter() },
            MachineCategory.IFMS or MachineCategory.IDIMS => new MsdialDimsDataStorage { AnalysisFiles = files, MsdialDimsParameter = new MsdialDimsParameter(isImaging: category == MachineCategory.IDIMS, isLabUseOnly: false) },
            MachineCategory.IMMS or MachineCategory.IIMMS => new MsdialImmsDataStorage { AnalysisFiles = files, MsdialImmsParameter = new MsdialImmsParameter(isImaging: category == MachineCategory.IIMMS, isLabUseOnly: false) },
            MachineCategory.GCMS => new MsdialGcmsDataStorage { AnalysisFiles = files, MsdialGcmsParameter = CreateGcmsParameter() },
            _ => throw new ArgumentException(category.ToString()),
        };
        storage.DataBases = DataBaseStorage.CreateEmpty();
        storage.DataBaseMapper = new DataBaseMapper();
        storage.Parameter.ProjectParam.TargetOmics = omics;
        storage.Parameter.ProjectParam.ProjectFolderPath = Path.GetTempPath();
        prepare?.Invoke(storage.Parameter);
        var model = new MethodSettingModel(option, new AnalysisFileBeanModelCollection(files), new AlignmentFileBeanModelCollection([], files),
            storage, (_, _, _) => Task.CompletedTask,
            new FilePropertiesModel(storage.Parameter.ProjectParam), new StudyContextModel(storage.Parameter.ProjectParam), new MessageBroker());
        if (model.MobilitySettingModel is { } mobility) {
            // Without the calibration a run asks a question first.
            mobility.IsAllCalibrantDataImported = true;
        }
        return model;

        MsdialGcmsParameter CreateGcmsParameter() {
            var parameter = new MsdialGcmsParameter { RetentionType = RetentionType.RI, };
            parameter.ChromDecBaseParam.AccuracyType = AccuracyType.IsNominal;
            parameter.RefSpecMatchBaseParam.FileIdRiInfoDictionary = files.ToDictionary(file => file.AnalysisFileId, _ => new RiDictionaryInfo());
            return parameter;
        }
    }

    /// <summary>Every public property of the parameter and of the objects in it: the path of the property and its value.</summary>
    public static SortedDictionary<string, string> Fields(ParameterBase parameter) {
        var fields = new SortedDictionary<string, string>(StringComparer.Ordinal);
        Add(string.Empty, parameter, []);
        return fields;

        void Add(string path, object? value, object[] parents) {
            switch (value) {
                case null:
                    fields[path] = "null";
                    return;
                case string or DateTime or TimeSpan or Guid or Enum:
                case var _ when value.GetType().IsPrimitive || value is decimal:
                    fields[path] = Convert.ToString(value, CultureInfo.InvariantCulture)!;
                    return;
            }
            if (parents.Any(parent => ReferenceEquals(parent, value))) {
                return;
            }
            object[] all = [.. parents, value];
            if (value is IEnumerable items) {
                var index = 0;
                foreach (var item in items) {
                    Add($"{path}[{index++}]", item, all);
                }
                fields[$"{path}.Count"] = index.ToString();
                return;
            }
            foreach (var property in value.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public).Where(property => property.CanRead && property.GetIndexParameters().Length == 0)) {
                object? inner;
                try {
                    inner = property.GetValue(value);
                }
                catch (TargetInvocationException ex) {
                    inner = ex.InnerException!.GetType().Name;
                }
                Add($"{path}.{property.Name}", inner, all);
            }
        }
    }

    /// <summary>The fields that differ, each with its two values.</summary>
    public static string[] Differences(IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> after) => before.Keys.Union(after.Keys)
        .Where(key => !before.TryGetValue(key, out var a) || !after.TryGetValue(key, out var b) || a != b)
        .Select(key => $"{key}: {(before.TryGetValue(key, out var a) ? a : "missing")} -> {(after.TryGetValue(key, out var b) ? b : "missing")}")
        .ToArray();
}
