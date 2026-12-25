using CompMs.Common.DataObj;
using CompMs.RawDataHandler.Core;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CompMs.MsdialCore.Acquisition;

/// <summary>
/// What MS-DIAL's raw data reader tells about an MS acquisition: a summary, the ion source settings
/// the vendor's reader reports, and the scan cycle worked out from the spectra.
/// </summary>
public sealed class RawDataConditions
{
    public RawDataConditions(ConditionSection? summary, ConditionSection? ionSource, MsAcquisitionCycle? cycle, string? acquisitionType, string? polarity, IReadOnlyList<string> errors) {
        Summary = summary;
        IonSource = ionSource;
        Cycle = cycle;
        AcquisitionType = acquisitionType;
        Polarity = polarity;
        Errors = errors ?? Array.Empty<string>();
    }

    public ConditionSection? Summary { get; }
    public ConditionSection? IonSource { get; }
    public MsAcquisitionCycle? Cycle { get; }

    /// <summary>DDA, DIA and so on, when the reader could tell.</summary>
    public string? AcquisitionType { get; }
    public string? Polarity { get; }

    /// <summary>Why a part could not be read.</summary>
    public IReadOnlyList<string> Errors { get; }
}

/// <summary>
/// Reads the acquisition through MS-DIAL's own raw data reader (RawDataHandler), which opens every format MS-DIAL analyzes.
/// </summary>
public static class RawDataConditionsReader
{
    private const int MaxSpectrumHeaders = 5000;

    /// <param name="methodSettings">Scan events the method file sets, used where the raw data reader gives none.</param>
    public static RawDataConditions Read(string path, IReadOnlyList<MsEventSetting>? methodSettings = null) {
        var errors = new List<string>();
        RawDataMetadata? metadata = null;
        try {
            metadata = new RawMetadataAccess().Read(path, new RawMetadataReadOptions { MaxSpectrumHeaders = MaxSpectrumHeaders });
        }
        catch (Exception ex) {
            // The vendor readers behind RawMetadataAccess throw their own exception types.
            errors.Add($"The instrument summary could not be read: {ex.Message}");
        }

        IReadOnlyList<ScanRecord>? scans = null;
        try {
            scans = ReadScans(path);
        }
        catch (Exception ex) {
            errors.Add($"The spectra could not be read to work out the scan cycle: {ex.Message}");
        }

        var settings = metadata is null ? new List<MsEventSetting>() : EventSettings(metadata);
        if (settings.Count == 0 && methodSettings is not null) {
            settings.AddRange(methodSettings);
        }
        var cycle = scans is null ? null : MsAcquisitionCycleAnalyzer.Analyze(scans, settings);

        string? method = null, polarity = null;
        if (metadata?.Acquisition is { } acquisition) {
            if (acquisition.Method is not null && acquisition.Method.Value != default) {
                method = acquisition.Method.Value.ToString();
            }
            if (acquisition.Polarity is not null && acquisition.Polarity.Value != default) {
                polarity = acquisition.Polarity.Value.ToString();
            }
        }
        return new RawDataConditions(
            metadata is null ? null : Summarize(metadata),
            metadata is null ? null : IonSource(metadata.VendorFields),
            cycle,
            method,
            polarity,
            errors);
    }

    private static IReadOnlyList<ScanRecord> ReadScans(string path) {
        using var access = new RawDataAccess(path, 0, false, false, true);
        var spectra = access.GetMeasurement()?.SpectrumList;
        if (spectra is null) {
            return Array.Empty<ScanRecord>();
        }
        return spectra.Select(s => new ScanRecord(
                s.ScanStartTimeUnit == Units.Second ? s.ScanStartTime / 60 : s.ScanStartTime,
                s.MsLevel,
                s.ExperimentID,
                // SCIEX's reader puts the energy on the precursor only.
                s.CollisionEnergy > 0 ? s.CollisionEnergy : s.Precursor?.CollisionEnergy ?? 0,
                s.LowestObservedMz,
                s.HighestObservedMz))
            .ToArray();
    }

    /// <summary>
    /// The scan events the vendor's reader lists. Shimadzu's reader gives each event's m/z range and collision energy;
    /// SCIEX's gives the scan type of each experiment.
    /// </summary>
    internal static List<MsEventSetting> EventSettings(RawDataMetadata metadata) {
        var settings = new List<MsEventSetting>();
        foreach (var experiment in metadata.Experiments ?? new List<RawExperimentMetadata>()) {
            if (!int.TryParse(experiment.Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) {
                continue;
            }
            var fields = experiment.VendorFields ?? new Dictionary<string, string>();
            var level = 0;
            if (fields.TryGetValue("ms_level", out var levelText)) {
                int.TryParse(levelText, NumberStyles.Integer, CultureInfo.InvariantCulture, out level);
            }
            else if (fields.TryGetValue("parent_event", out var parent)) {
                level = parent == "0" ? 1 : 2;
            }
            if (level == 0) {
                continue;
            }
            var low = Number(fields, "start_mz");
            var high = Number(fields, "end_mz");
            var energy = level > 1 && Number(fields, "collision_energy") is double ce && ce > 0 ? Format(ce) : null;
            settings.Add(new MsEventSetting(id, level, string.IsNullOrEmpty(experiment.Name) ? null : experiment.Name, low, high, energy));
        }
        return settings;
    }

    // Shimadzu's reader reports these ion source settings. Only the ones whose values match LabSolutions' own display are shown.
    private static readonly (string Key, string Name, string Unit)[] IonSourceFields = new[]
    {
        ("ion_source_nebulizing_gas_flow", "Nebulizing gas flow", "L/min"),
        ("ion_source_heating_gas_flow", "Heating gas flow", "L/min"),
        ("ion_source_drying_gas_flow", "Drying gas flow", "L/min"),
        ("ion_source_interface_temperature", "Interface temperature", "°C"),
    };

    internal static ConditionSection? IonSource(IReadOnlyDictionary<string, string>? fields) {
        if (fields is null) {
            return null;
        }
        var items = new List<ConditionItem>();
        foreach (var (key, name, unit) in IonSourceFields) {
            if (fields.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)) {
                items.Add(new ConditionItem(name, value.Trim(), unit));
            }
        }
        return items.Count > 0 ? new ConditionSection("Ion source", items) : null;
    }

    internal static ConditionSection Summarize(RawDataMetadata metadata) {
        var items = new List<ConditionItem>();
        void Add(string name, string? value, string? unit = null) {
            if (!string.IsNullOrWhiteSpace(value)) {
                items.Add(new ConditionItem(name, value!.Trim(), unit));
            }
        }

        var instrument = metadata.Instrument;
        if (instrument is not null) {
            Add("Manufacturer", instrument.Manufacturer?.Value);
            Add("Model", instrument.Model?.Value);
            if (instrument.Name?.Value is string name && name.Trim() != "0") {
                Add("Instrument name", name);
            }
            Add("Ion source", instrument.IonSource?.Value);
            Add("Software version", instrument.SoftwareVersion?.Value);
        }
        var run = metadata.Run;
        if (run is not null) {
            Add("Acquisition method", run.AcquisitionMethodName?.Value);
            if (run.AcquisitionStartTime?.Value is DateTimeOffset start) {
                Add("Acquired", start.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
            }
            if (run.LowestMz?.Value is double low && run.HighestMz?.Value is double high) {
                Add("m/z range seen in the spectra", $"{Format(low)} – {Format(high)}", "m/z");
            }
            if (run.StartTimeMinutes?.Value is double first && run.EndTimeMinutes?.Value is double last) {
                Add("Time range of the data", $"{Format(first)} – {Format(last)}", "min");
            }
        }
        var acquisition = metadata.Acquisition;
        if (acquisition is not null) {
            if (acquisition.Polarity is not null && acquisition.Polarity.Value != default) {
                Add("Polarity", acquisition.Polarity.Value.ToString());
            }
            if (acquisition.Method is not null && acquisition.Method.Value != default) {
                Add("Acquisition type", acquisition.Method.Value.ToString());
            }
            if (acquisition.MsLevels is { Count: > 0 }) {
                Add("MS levels", string.Join(", ", acquisition.MsLevels.Distinct().OrderBy(l => l)));
            }
            if (acquisition.CollisionEnergies is { Count: > 0 }) {
                // Spectrum headers carry one energy per spectrum, so a ramp or spread (SCIEX CES, Shimadzu CE range) shows as its base value.
                Add("Collision energy in the spectra (spread not shown)", string.Join(", ", acquisition.CollisionEnergies.Select(Format).Distinct().Take(20)), "eV");
            }
        }
        return new ConditionSection("Instrument and data (MS-DIAL's raw data reader)", items);
    }

    private static double? Number(IReadOnlyDictionary<string, string> fields, string key) {
        return fields.TryGetValue(key, out var text) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    private static string Format(double value) => ShimadzuLcdConditionsReader.Format(value);
}
