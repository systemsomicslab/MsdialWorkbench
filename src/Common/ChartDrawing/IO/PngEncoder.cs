using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows;

namespace CompMs.Graphics.IO
{
    public class PngEncoder : IElementEncoder {
        public const double DefaultDpi = 300d;

        public double HorizontalDpi { get; }
        public double VerticalDpi { get; }
        public PngEncoder() : this(DefaultDpi, DefaultDpi) {

        }
        public PngEncoder(double horizontalDpi, double verticalDpi) {
            HorizontalDpi = horizontalDpi;
            VerticalDpi = verticalDpi;
        }

        public void Save(FrameworkElement element, Stream stream) {
            var png = RasterImage.Render(element, HorizontalDpi, VerticalDpi).EncodePng();
            stream.Write(png, 0, png.Length);
        }

        public object Get(FrameworkElement element){
            var png = RasterImage.Render(element, HorizontalDpi, VerticalDpi).EncodePng();
            // GDI+ needs the stream for the bitmap's lifetime.
            return new Bitmap(new MemoryStream(png));
        }

        public Task<byte[]> EncodeAsync(FrameworkElement element) {
            return RasterImage.RenderAsync(element, HorizontalDpi, VerticalDpi, image => image.EncodePng());
        }

        public Task<Func<IDataObject>> CreateClipboardDataAsync(FrameworkElement element) {
            return RasterImage.RenderAsync(element, HorizontalDpi, VerticalDpi, image => image.CreateClipboardData());
        }
    }
}
