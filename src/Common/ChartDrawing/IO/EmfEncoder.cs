using BCDev.XamlToys; // This comes from http://xamltoys.codeplex.com/. Unfortunately the repo no longer exists. We gratefully use+modify it here.
using System;
using System.Drawing.Imaging;
using System.IO;
using System.Threading.Tasks;
using System.Windows;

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

        public Task<byte[]> EncodeAsync(FrameworkElement element) {
            return Task.FromResult(Encode(element));
        }

        public Task<Func<IDataObject>> CreateClipboardDataAsync(FrameworkElement element) {
            var emf = Encode(element);
            // Offer only the metafile; WPF's automatic conversions of it are slow.
            // A Metafile handle can be taken only once, so each data object gets its own Metafile.
            Func<IDataObject> create = () => {
                var data = new DataObject();
                data.SetData(DataFormats.EnhancedMetafile, new Metafile(new MemoryStream(emf, writable: false)), false);
                return data;
            };
            return Task.FromResult(create);
        }

        private byte[] Encode(FrameworkElement element) {
            using (var memory = new MemoryStream()) {
                SetElementAsImageToStream(element, memory);
                return memory.ToArray();
            }
        }

        private void SetElementAsImageToStream(FrameworkElement element, Stream stream) {
            var drawing = Utility.GetDrawingFromXaml(element);

            using (var graphics = Utility.CreateEmf(stream, drawing.Bounds))
            {
                Utility.RenderDrawingToGraphics(drawing, graphics);
            }
        }
    }
}
