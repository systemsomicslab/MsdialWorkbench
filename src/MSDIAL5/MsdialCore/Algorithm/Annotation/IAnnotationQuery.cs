using CompMs.Common.DataObj.Property;
using CompMs.Common.Interfaces;
using CompMs.Common.Parameter;
using CompMs.MsdialCore.DataObj;
using System.Collections.Generic;

namespace CompMs.MsdialCore.Algorithm.Annotation
{
    public interface IAnnotationQuery<out TResult>
    {
        IMSIonProperty Property { get; }
        IMSScanProperty Scan { get; }
        IMSScanProperty NormalizedScan { get; }
        /// <summary>The isotopic peaks of the measured ion, read for a charge of one.</summary>
        IReadOnlyList<IsotopicPeak> Isotopes { get; }
        IonFeatureCharacter IonFeature { get; }
        MsRefSearchParameterBase Parameter { get; }
        /// <summary>
        /// The isotopic peaks of the measured ion to compare with a library ion of <paramref name="adduct"/>. They are read at the
        /// spacing of its charge: at +1 m/z a doubly charged ion has its M+2, not its M+1.
        /// </summary>
        /// <returns>Null when the query holds no spectrum to read them from. The isotopes are then not compared.</returns>
        IReadOnlyList<IsotopicPeak>? GetIsotopes(AdductIon? adduct);
        IEnumerable<TResult> FindCandidates(bool forceFind = false);
    }
}
