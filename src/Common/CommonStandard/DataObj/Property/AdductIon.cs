using CompMs.Common.Enum;
using CompMs.Common.Parser;
using MessagePack;
using MessagePack.Formatters;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace CompMs.Common.DataObj.Property
{
    /// <summary>
    /// This is the storage of adduct ion information.
    /// </summary>
    [MessagePackObject]
    [MessagePackFormatter(typeof(AdductIonFormatter))]
    public class AdductIon
    {
        private static readonly AsyncLocal<Dictionary<string, bool>?> CapturedSelections = new AsyncLocal<Dictionary<string, bool>?>();

        /// <summary>Captures saved inclusion flags without changing cached adducts while reading a parameter file.</summary>
        public static IDisposable CaptureSelections(out Dictionary<string, bool> selections) {
            if (CapturedSelections.Value is not null) {
                throw new InvalidOperationException("Adduct selection capture is already active.");
            }
            selections = new Dictionary<string, bool>(StringComparer.Ordinal);
            CapturedSelections.Value = selections;
            return new SelectionCapture();
        }

        private sealed class SelectionCapture : IDisposable {
            public void Dispose() {
                CapturedSelections.Value = null;
            }
        }
        /// <summary>
        /// Initializes a new instance of the AdductIon class.
        /// <para>
        /// This constructor is preserved for use with MessagePack for C#, and direct usage is deprecated. If used as a default value,
        /// consider using the AdductIon.Default property. If you know the AdductIonName, consider using the AdductIon.GetAdductIon method.
        /// </para>
        /// </summary>
        [SerializationConstructor]
        [Obsolete("Use GetAdductIon static method.")]
        public AdductIon() { }

        [Key(0)]
        public double AdductIonAccurateMass { get; set; }

        public double ConvertToMz(double exactMass) {
            double precursorMz = (exactMass * AdductIonXmer + AdductIonAccurateMass) / ChargeNumber;
            if (IonMode == IonMode.Positive) {
                precursorMz -= 0.0005485799 * ChargeNumber;
            }
            else {
                precursorMz += 0.0005485799 * ChargeNumber;
            }
            return precursorMz;
        }

        public double ConvertToExactMass(double mz) {
            double monoIsotopicMass = (mz * ChargeNumber - AdductIonAccurateMass) / AdductIonXmer;
            if (IonMode == IonMode.Positive) {
                monoIsotopicMass += 0.0005485799 * ChargeNumber;
            }
            else {
                monoIsotopicMass -= 0.0005485799 * ChargeNumber;
            }
            return monoIsotopicMass;
        }

        [Key(1)]
        public int AdductIonXmer { get; set; }
        [Key(2)]
        public string AdductIonName { get; set; } = string.Empty;
        [Key(3)]
        public int ChargeNumber { get; set; }
        [Key(4)]
        public IonMode IonMode { get; set; }
        [Key(5)]
        public bool FormatCheck { get; set; }
        [Key(6)]
        public double M1Intensity { get; set; }
        [Key(7)]
        public double M2Intensity { get; set; }
        [Key(8)]
        public bool IsRadical { get; set; }
        [Key(9)]
        public bool IsIncluded { get; set; } // used for applications

        [IgnoreMember]
        public bool HasAdduct => !string.IsNullOrEmpty(AdductIonName);
        [IgnoreMember]
        public bool IsFA => AdductIonName == "[M+HCOO]-" || AdductIonName == "[M+FA-H]-";
        [IgnoreMember]
        public bool IsHac => AdductIonName == "[M+CH3COO]-" || AdductIonName == "[M+Hac-H]-";
        [IgnoreMember]
        public bool IsHco3 => AdductIonName == "[M+HCO3]-";

        public override string ToString() {
            return AdductIonName;
        }

        /// <summary>
        /// This method returns the AdductIon class variable from the adduct string.
        /// </summary>
        /// <param name="adductName">Add the formula string such as "C6H12O6"</param>
        /// <returns>AdductIon</returns>
        public static AdductIon GetAdductIon(string? adductName) {
            return ADDUCT_IONS.GetOrAdd(adductName ?? string.Empty);
        }

        private static AdductIon GetAdductIonCore(string adductName) {
#pragma warning disable CS0618 // Type or member is obsolete
            AdductIon adduct = new AdductIon() { AdductIonName = adductName };
#pragma warning restore CS0618 // Type or member is obsolete

            if (!AdductIonParser.IonTypeFormatChecker(adductName)) {
                adduct.FormatCheck = false;
                return adduct;
            }

            var chargeNum = AdductIonParser.GetChargeNumber(adductName);
            if (chargeNum == -1) {
                adduct.FormatCheck = false;
                return adduct;
            }

            var adductIonXmer = AdductIonParser.GetAdductIonXmer(adductName);
            var ionType = AdductIonParser.GetIonType(adductName);
            var isRadical = AdductIonParser.GetRadicalInfo(adductName);

            (var accurateMass, var m1Intensity, var m2Intensity) = AdductIonParser.CalculateAccurateMassAndIsotopeRatio(adduct.AdductIonName);
            adduct.AdductIonAccurateMass += accurateMass;
            adduct.M1Intensity += m1Intensity;
            adduct.M2Intensity += m2Intensity;

            adduct.AdductIonXmer = adductIonXmer;
            adduct.ChargeNumber = chargeNum;
            adduct.FormatCheck = true;
            adduct.IonMode = ionType;
            adduct.IsRadical = isRadical;

            return adduct;
        }

        public static AdductIon GetStandardAdductIon(int charge, IonMode ionMode) {
            switch (ionMode) {
                case IonMode.Positive:
                    if (charge >= 2)
                        return GetAdductIon($"[M+{charge}H]{charge}+");
                    else
                        return GetAdductIon("[M+H]+");
                case IonMode.Negative:
                    if (charge >= 2)
                        return GetAdductIon($"[M-{charge}H]{charge}-");
                    else
                        return GetAdductIon("[M-H]-");
                default:
                    return Default;
            }
        }

#pragma warning disable CS0618 // Type or member is obsolete
        public static readonly AdductIon Default = new AdductIon();
#pragma warning restore CS0618 // Type or member is obsolete

        private static readonly AdductIons ADDUCT_IONS = new AdductIons();

        class AdductIons {
            private readonly ConcurrentDictionary<string, AdductIon> _dictionary;
            public AdductIons() {
                _dictionary = new ConcurrentDictionary<string, AdductIon>();
                _dictionary.TryAdd(Default.AdductIonName, Default);
                var hac = GetAdductIonCore("[M+CH3COO]-");
                _dictionary.TryAdd("[M+CH3COO]-", hac);
                _dictionary.TryAdd("[M+Hac-H]-", hac);
                var fa = GetAdductIonCore("[M+HCOO]-");
                _dictionary.TryAdd("[M+HCOO]-", fa);
                _dictionary.TryAdd("[M+FA-H]-", fa);
            }

            public AdductIon GetOrAdd(string adduct) {
                return _dictionary.GetOrAdd(adduct, GetAdductIonCore);
            }
        }

        internal class AdductIonFormatter : IMessagePackFormatter<AdductIon?>
        {
            public AdductIon Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options) {
                if (reader.TryReadNil()) {
                    return Default;
                }
                var count = reader.ReadArrayHeader();
                if (count < 3) {
                    for (int i = 0; i < count; i++) {
                        reader.Skip();
                    }
                    return Default;
                }
                reader.Skip();
                reader.Skip();
                var name = reader.ReadString();
                var adduct = GetAdductIon(name);
                reader.Skip();
                reader.Skip();
                reader.Skip();
                // The M1 and M2 intensities of the file are not copied into the adduct, which everything in the process shares.
                // GetAdductIon calculated them from the name; a file of an earlier version can hold other numbers.
                reader.Skip();
                reader.Skip();
                reader.Skip();
                var included = reader.ReadBoolean();
                if (CapturedSelections.Value is { } selections) {
                    selections[adduct.AdductIonName] = included;
                }
                else {
                    adduct.IsIncluded |= included;
                }
                return adduct;
            }

            public void Serialize(ref MessagePackWriter writer, AdductIon value, MessagePackSerializerOptions options) {
                //var formatter = DynamicObjectResolver.Instance.GetFormatterWithVerify<AdductIon>();
                //formatter.Serialize(ref writer, value, options);
                if (value is null)
                {
                    writer.WriteNil();
                    return;
                }

                writer.WriteArrayHeader(10);

                writer.Write(value.AdductIonAccurateMass); // Key 0
                writer.Write(value.AdductIonXmer);         // Key 1
                writer.Write(value.AdductIonName);         // Key 2
                writer.Write(value.ChargeNumber);          // Key 3
                writer.Write((int)value.IonMode);          // Key 4
                writer.Write(value.FormatCheck);           // Key 5
                writer.Write(value.M1Intensity);           // Key 6
                writer.Write(value.M2Intensity);           // Key 7
                writer.Write(value.IsRadical);             // Key 8
                writer.Write(value.IsIncluded);            // Key 9
            }
        }
    }


    /// <summary>
    /// this is used in LC-MS project
    /// the queries are used in PosNegAmalgamator.cs of MsdialLcmsProcess assembly
    /// </summary>
    [MessagePackObject]
    public class AdductDiff {
        public AdductDiff(AdductIon posAdduct, AdductIon negAdduct) : this(posAdduct, negAdduct, posAdduct.AdductIonAccurateMass - negAdduct.AdductIonAccurateMass) {

        }

        [SerializationConstructor]
        public AdductDiff(AdductIon posAdduct, AdductIon negAdduct, double diff) {
            PosAdduct = posAdduct;
            NegAdduct = negAdduct;
            Diff = diff;
        }

        #region // properties
        [Key(0)]
        public AdductIon PosAdduct { get; }
        [Key(1)]
        public AdductIon NegAdduct { get; }
        [Key(2)]
        public double Diff { get; } // pos - neg
        #endregion
    }
}
