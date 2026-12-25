using CompMs.MsdialCore.Parameter;
using System.Collections.Generic;

namespace CompMs.App.Msdial.Model.Setting;

/// <summary>
/// The m/z tolerances that fit a kind of mass spectrometer. A Q-TOF (a timsTOF is one) has the defaults of the program,
/// 0.01 and 0.025. The numbers of an Orbitrap are the examples of the tutorial's parameter reference: 0.005 for MS1, and
/// 0.01 for MS/MS, which stands there for the comparison with a library.
/// </summary>
public sealed class InstrumentTolerance
{
    private InstrumentTolerance(string name, float ms1, float ms2) {
        Name = name;
        Ms1 = ms1;
        Ms2 = ms2;
    }

    public string Name { get; }

    public float Ms1 { get; }

    public float Ms2 { get; }

    /// <summary>What a new project starts with.</summary>
    public static InstrumentTolerance NotChosen { get; } = CreateDefault();

    public static InstrumentTolerance QTof { get; } = new("Q-TOF or timsTOF", .01f, .025f);

    public static InstrumentTolerance OrbitrapOrFtIcr { get; } = new("Orbitrap or FT-ICR", .005f, .01f);

    public static IReadOnlyList<InstrumentTolerance> All { get; } = [NotChosen, QTof, OrbitrapOrFtIcr];

    // What a list shows and a screen reader reads.
    public override string ToString() => Name;

    private static InstrumentTolerance CreateDefault() {
        var parameter = new PeakPickBaseParameter();
        return new("Not chosen", parameter.CentroidMs1Tolerance, parameter.CentroidMs2Tolerance);
    }
}
