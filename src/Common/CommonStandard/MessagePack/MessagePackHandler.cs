using MessagePack;
using MessagePack.Resolvers;
using Rfx.Riken.OsakaUniv;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;

namespace CompMs.Common.MessagePack {
    public static class MessagePackDefaultHandler {
        public static T LoadFromFile<T>(string path) {
            T res;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read)) {
                res = LoadFromStream<T>(fs);
            }
            return res;
        }
        public static T LoadFromStream<T>(Stream s) {
            return MessagePackSerializer.Deserialize<T>(s, MessagePackSerializerOptions.Standard.WithCompression(MessagePackCompression.Lz4Block).WithResolver(StandardResolver.Instance));
        }

        public static void SaveToFile<T>(T obj, string path) {
            using (var fs = new FileStream(path, FileMode.Create)) {
                SaveToStream(obj, fs);
            }
        }
        public static void SaveToStream<T>(T obj, Stream s) {
            MessagePackSerializer.Serialize(s, obj, MessagePackSerializerOptions.Standard.WithCompression(MessagePackCompression.Lz4Block).WithResolver(StandardResolver.Instance));
        }

        // large list
        public static void SaveLargeListToFile<T>(List<T> obj, string path)
        {
            using (var fs = new FileStream(path, FileMode.Create))
            {
                LargeListMessagePack.Serialize<T>(fs, obj);
            }
        }
        public static void SaveLargeListToStream<T>(List<T> obj, Stream s) {
            LargeListMessagePack.Serialize(s, obj);
        }

        public static List<T> LoadLargerListFromFile<T>(string path)
        {
            List<T> res;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read))
            {
                res = LoadLargerListFromStream<T>(fs);
            }
            return res;
        }

        public static List<T> LoadLargerListFromStream<T>(Stream s) {
            return LargeListMessagePack.Deserialize<T>(s);
        }

        public static IEnumerable<List<T>> LoadIncrementalLargerListFromFile<T>(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read))
            {
                foreach (var res in LoadIncrementalLargerListFromStream<T>(fs)) {
                    yield return res;
                }
            }
        }

        public static IEnumerable<List<T>> LoadIncrementalLargerListFromStream<T>(Stream s) {
            return LargeListMessagePack.DeserializeIncremental<T>(s);
        }

        public static T LoadLargerListAtFromStream<T>(Stream s, int index) {
            return LargeListMessagePack.DeserializeAt<T>(s, index);
        }
    }

    /// <summary>
    /// The binary copy of a database file of MS-FINDER, "name_bin.esd" beside "name.esd", which is read faster than
    /// the text. It is used only for the text file it was made from; see <see cref="SourceFileRecord"/>.
    /// </summary>
    public static class MessagePackMsFinderHandler
    {
        private static string tag = "_bin";

        /// <summary>
        /// Writes the binary copy of the text file <paramref name="path"/> and replaces an older one. Where it cannot
        /// be written, the text is read again the next time.
        /// </summary>
        public static void SaveToFile<T>(T obj, string path)
        {
            var filePath = GetNewFileName(path);
            // One name for all, so that what a stopped program left is written over and does not stay in the folder.
            var newFilePath = filePath + ".tmp";
            try {
                var source = SourceFileRecord.Of(path);
                using (var fs = new FileStream(newFilePath, FileMode.Create, FileAccess.Write, FileShare.None)) {
                    MessagePackDefaultHandler.SaveToStream<T>(obj, fs);
                    source.WriteTo(fs);
                }
                File.Delete(filePath);
                File.Move(newFilePath, filePath);
            }
            // MessagePack wraps what the stream throws, such as the IOException of a full disk.
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is MessagePackSerializationException)
            {
                Console.WriteLine("The binary copy {0} was not written: {1}", filePath, (ex.InnerException ?? ex).Message);
                try {
                    File.Delete(newFilePath);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) {
                    // Another program writes it at this moment.
                }
            }
        }

        /// <summary>Reads the binary copy of the text file <paramref name="path"/>; the default when there is none made from it.</summary>
        public static T LoadFromFile<T>(string path)
        {
            var filePath = GetNewFileName(path);
            if (!File.Exists(filePath)) return default(T);
            if (SourceFileRecord.ReadFrom(filePath)?.IsOf(path) != true) {
                Console.WriteLine("{0} was not made from the present {1} and is made again.", Path.GetFileName(filePath), Path.GetFileName(path));
                return default(T);
            }
            return MessagePackDefaultHandler.LoadFromFile<T>(filePath);
        }

        public static bool IsBinaryCopy(string path) => Path.GetFileNameWithoutExtension(path).EndsWith(tag, StringComparison.OrdinalIgnoreCase);

        /// <summary>The SHA-256 of a database file, from its binary copy when that was made from it.</summary>
        public static string GetSha256(string path)
        {
            var filePath = GetNewFileName(path);
            var source = File.Exists(filePath) ? SourceFileRecord.ReadFrom(filePath) : null;
            return (source?.IsOf(path) == true ? source : SourceFileRecord.Of(path)).Sha256;
        }

        private static string GetNewFileName(string path)
        {
            var fileDir = Path.GetDirectoryName(path);
            var fileName = Path.GetFileNameWithoutExtension(path);
            var extention = Path.GetExtension(path);
            return Path.Combine(fileDir, fileName + tag + extention);
        }

    }


    public static class MessagePackHandler {
        const int version = 2;
        public static void SaveToFile<T>(T obj, string path) {
            string newPath;
            if (Path.GetExtension(path).Length > 4)
                newPath = path;
            else
                newPath = path + version;

            if (typeof(T) == typeof(AlignmentResultBean)) {
                AlignmentResultBeanMethods.SaveAlignmentResultBeanToFile((AlignmentResultBean)(object)obj, newPath);
                return;
            }
            else if(typeof(T) == typeof(SavePropertyBean))
            {
                SavePropertyBeanMethods.SaveSavePropertyBeanToFile((SavePropertyBean)(object)obj, newPath);
                return;
            }
            else
            {
                MessagePackDefaultHandler.SaveToFile<T>(obj, newPath);
                return;
            }

            #region old (should be deleted)
            /*
            // check alignment file size (it there are >400 files, AlignedPeakPropertyBean will be saved separately)
            var collection = ((AlignmentResultBean)(object)obj).AlignmentPropertyBeanCollection;
            if (collection == null) return;

            var matrixSize = collection.Count * collection[0].AlignedPeakPropertyBeanCollection.Count;
            if (matrixSize < 1000000) {
                MessagePackDefaultHandler.SaveToFile<T>(obj, newPath);
                return;
            }
            //if (collection.Count < 3000 || collection[0].AlignedPeakPropertyBeanCollection.Count < 400) {
            //    MessagePackDefaultHandler.SaveToFile<T>(obj, newPath);
            //    return;
            //}

            // AlignedPeakPropertyBean file will be saved separately
            var dirPath = Path.GetDirectoryName(newPath) + "\\" + Path.GetFileNameWithoutExtension(newPath) + "_AlignedPeakPropertyBeans";
            if (!Directory.Exists(dirPath))
                Directory.CreateDirectory(dirPath);

            var counter = 0;
            var peakProperty = collection.Select(x => x.AlignedPeakPropertyBeanCollection).ToList();
            foreach (var bean in collection) {
                var filePath = dirPath + "\\AlignedPeakPropertyBean_" + counter + ".arf" + version;
                MessagePackDefaultHandler.SaveToFile<ObservableCollection<AlignedPeakPropertyBean>>(bean.AlignedPeakPropertyBeanCollection, filePath);
                bean.AlignedPeakPropertyBeanCollection = new ObservableCollection<AlignedPeakPropertyBean>();
                counter++;
            }
            MessagePackDefaultHandler.SaveToFile<T>(obj, newPath);
            for(var i = 0; i < peakProperty.Count; i++) {
                collection[i].AlignedPeakPropertyBeanCollection = peakProperty[i];
            }
            */
            #endregion
        }

        public static T LoadFromFile<T>(string path) {
            T res; string newPath;
            newPath = path;
            if (Path.GetExtension(path).Length > 4)
                newPath = path;
            else
                newPath = path + version;

            try {
                res = MessagePackDefaultHandler.LoadFromFile<T>(newPath);
              
                if (typeof(T) == typeof(AlignmentResultBean))
                 {
                    AlignmentResultBeanMethods.LoadAlignmentResultBeanFromFile((AlignmentResultBean)(object)res, newPath);
                    return res;
                }
                else if (typeof(T) == typeof(SavePropertyBean))
                {
                    SavePropertyBeanMethods.LoadSavePropertyBeanFromFile((SavePropertyBean)(object)res, newPath);
                    return res;
                }
            }
            catch (Exception) {
                try {
                    res = (T)LoadFromXmlFile(path, typeof(T));
                }
                catch (Exception) {
                    try {
                        res = (T)LoadFromXmlFile(path.Remove(path.Length), typeof(T));
                    }
                    catch (Exception) {
                        res = default(T);
                    }
                }
                if(res != null)
                    SaveToFile<T>(res, path);
            }                   
              
            return res;
        }

        public static object LoadFromXmlFile(string path, Type type) {
            var serializer = new DataContractSerializer(type);
            var fs = new FileStream(path, FileMode.Open, FileAccess.Read);
            object obj = serializer.ReadObject(fs);
            fs.Close();
            return obj;
        }

    }
}
