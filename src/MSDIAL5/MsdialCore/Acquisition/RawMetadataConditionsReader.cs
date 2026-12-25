using CompMs.Common.DataObj;
using CompMs.RawDataHandler.Core;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CompMs.MsdialCore.Acquisition;

/// <summary>
/// Summarizes the MS acquisition from the metadata MS-DIAL's raw data reader extracts:
/// the instrument, polarity, acquisition method, m/z range and collision energies.
/// </summary>
public static class RawMetadataConditionsReader
{
    private const int MaxSpectrumHeaders = 5000;

    public static ConditionSection? Read(string path, out string? error) {
        error = null;
        RawDataMetadata metadata;
        try {
            metadata = new RawMetadataAccess().Read(path, new RawMetadataReadOptions { MaxSpectrumHeaders = MaxSpectrumHeaders });
        }
        catch (Exception ex) {
            // The vendor readers behind RawMetadataAccess throw their own exception types.
            error = ex.Message;
            return null;
        }
        return metadata is null ? null : Summarize(metadata);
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
                Add("Recorded m/z range", $"{Format(low)} – {Format(high)}");
            }
            if (run.StartTimeMinutes?.Value is double first && run.EndTimeMinutes?.Value is double last) {
                Add("Recorded time range", $"{Format(first)} – {Format(last)}", "min");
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
                Add("Collision energies in spectrum headers (spread not shown)", string.Join(", ", acquisition.CollisionEnergies.Select(Format).Distinct().Take(20)), "eV");
            }
        }
        return new ConditionSection("Summary from MS-DIAL's raw data reader", items);
    }

    private static string Format(double value) => ShimadzuLcdConditionsReader.Format(value);
}
