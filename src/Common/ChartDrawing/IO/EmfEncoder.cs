using BCDev.XamlToys; // This comes from http://xamltoys.codeplex.com/. Unfortunately the repo no longer exists. We gratefully use+modify it here.
using System;
using System.Drawing.Imaging;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace CompMs.Graphics.IO
{
    public class EmfEncoder : IElementEncoder
    {
        public void Save(FrameworkElement element, Stream stream) {
            SetElementAsImageToStream(element, stream);
        }

        public object Get(FrameworkElement element) {
            using (var memory = new MemoryStream()) {
                SetElementAsImageToStream(element, memory);

                memory.Seek(0, SeekOrigin.Begin);
                return new Metafile(memory);
            }
        }

        /// <summary>
        /// The element is captured before this method returns. Converting the drawing to a metafile
        /// runs on a background thread when the captured drawing can be frozen, otherwise on the calling thread.
        /// </summary>
        public Task<byte[]> EncodeAsync(FrameworkElement element) {
            var drawing = Utility.GetDrawingFromXaml(element);
            if (VisualDrawingCapture.TryFreezeCopy(drawing) is Drawing frozen) {
                return StaThread.Run(() => Encode(frozen));
            }
            return Task.FromResult(Encode(drawing));
        }

        public async Task<Func<IDataObject>> CreateClipboardDataAsync(FrameworkElement element) {
            var emf = await EncodeAsync(element).ConfigureAwait(false);
            // Offer only the metafile; WPF's automatic conversions of it are slow.
            // A Metafile handle can be taken only once, so each data object gets its own Metafile.
            return () => {
                var data = new DataObject();
                data.SetData(DataFormats.EnhancedMetafile, new Metafile(new MemoryStream(emf, writable: false)), false);
                return data;
            };
        }

        private static byte[] Encode(Drawing drawing) {
            using (var memory = new MemoryStream()) {
                WriteDrawing(drawing, memory);
                return memory.ToArray();
            }
        }

        private void SetElementAsImageToStream(FrameworkElement element, Stream stream) {
            WriteDrawing(Utility.GetDrawingFromXaml(element), stream);
        }

        private static void WriteDrawing(Drawing drawing, Stream stream) {
            using (var graphics = Utility.CreateEmf(stream, drawing.Bounds))
            {
                Utility.RenderDrawingToGraphics(drawing, graphics);
            }
        }
    }
}
