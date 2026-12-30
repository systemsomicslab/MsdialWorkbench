using CompMs.Common.Components;
using CompMs.Common.DataObj.Property;
using CompMs.Common.Enum;
using MessagePack;
using System;
using System.Collections.Generic;
using System.IO;

namespace CompMs.Common.MessagePack {
    public static class MoleculeMsRefMethods {
        const int version = 2;

        public static void SaveMspToFile(List<MoleculeMsReference> bean, string path) {
            MessagePackDefaultHandler.SaveLargeListToFile<MoleculeMsReference>(bean, path);
        }

        public static void SaveMspToStream(List<MoleculeMsReference> bean, Stream stream) {
            MessagePackDefaultHandler.SaveLargeListToStream(bean, stream);
        }

        public static List<MoleculeMsReference> LoadMspFromFile(string path) {
            return MessagePackDefaultHandler.LoadLargerListFromFile<MoleculeMsReference>(path);
        }

        internal delegate bool RecordFilter(IonMode ionMode, AdductIon adduct, string compoundClass);

        /// <summary>
        /// The records of a saved library that <paramref name="filter"/> keeps, in their order and as
        /// <see cref="LoadMspFromFile(string)"/> reads them. Only these are made into objects: a lipid library holds millions of
        /// records of the other ion mode and of adducts and classes that are not searched.
        /// </summary>
        /// <param name="compactSpectra">Stores the spectrum of each record in the compact form when it can be.</param>
        /// <param name="numThreads">How many threads make the records.</param>
        internal static List<MoleculeMsReference> LoadMspFromFile(string path, RecordFilter filter, bool compactSpectra, int numThreads) {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read)) {
                return LargeListMessagePack.DeserializeSelected<MoleculeMsReference>(
                    fs,
                    (ref SerializedItem item, MessagePackSerializerOptions options) => IsSelected(ref item, options, filter),
                    compactSpectra ? record => record?.TryCompactSpectrum() : null,
                    numThreads);
            }
        }

        // The keys of the members in MoleculeMsReference.
        private const int IonModeKey = 3;
        private const int AdductTypeKey = 10;
        private const int CompoundClassKey = 14;

        private static bool IsSelected(ref SerializedItem item, MessagePackSerializerOptions options, RecordFilter filter) {
            // What is missing in a null or shorter record gets its default when the record is read, so that one is read.
            if (item.Count <= CompoundClassKey) {
                return true;
            }
            var ionMode = item.GetMember(IonModeKey);
            var adductType = item.GetMember(AdductTypeKey);
            var compoundClass = item.GetMember(CompoundClassKey);
            return filter(
                options.Resolver.GetFormatterWithVerify<IonMode>().Deserialize(ref ionMode, options),
                options.Resolver.GetFormatterWithVerify<AdductIon>().Deserialize(ref adductType, options),
                compoundClass.ReadString());
        }

        public static List<MoleculeMsReference> LoadMspFromStream(Stream stream) {
            return MessagePackDefaultHandler.LoadLargerListFromStream<MoleculeMsReference>(stream);
        }
    }
}
