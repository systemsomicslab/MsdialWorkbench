using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CompMs.Graphics.IO;

/// <summary>
/// Premultiplied BGRA pixels of a rendered element. Plain bytes, so any thread can use it.
/// </summary>
internal sealed class RasterImage
{
    private readonly byte[] _pbgra;

    private RasterImage(int width, int height, double dpiX, double dpiY, byte[] pbgra) {
        Width = width;
        Height = height;
        DpiX = dpiX;
        DpiY = dpiY;
        _pbgra = pbgra;
    }

    public int Width { get; }
    public int Height { get; }
    public double DpiX { get; }
    public double DpiY { get; }

    /// <summary>
    /// Renders <paramref name="element"/> at the given resolution and runs <paramref name="finish"/> on the result.
    /// The element is captured before this method returns, so callers may restore its style right after the call.
    /// Rasterizing and <paramref name="finish"/> run on a background thread when the element can be captured as a drawing;
    /// otherwise the element is rasterized on the calling thread.
    /// </summary>
    public static Task<T> RenderAsync<T>(FrameworkElement element, double dpiX, double dpiY, Func<RasterImage, T> finish) {
        var width = Math.Max(1, (int)Math.Ceiling(element.ActualWidth * dpiX / 96d));
        var height = Math.Max(1, (int)Math.Ceiling(element.ActualHeight * dpiY / 96d));
        if (VisualDrawingCapture.TryCapture(element) is Drawing drawing) {
            return RenderInBandsAsync(drawing, width, height, dpiX, dpiY, finish);
        }
        var image = Render(element, width, height, dpiX, dpiY);
        return StaThread.Run(() => finish(image));
    }

    // RenderTargetBitmap rasterizes in software on one thread, and its time grows with the pixel count.
    // Splitting the image into horizontal bands rendered on separate threads uses the other cores.
    // Each band is rendered with a few extra rows above and below and then cropped,
    // so anti-aliased edges at the seams come out as in a single render.
    private const int MinBandHeight = 64;
    private const int MaxBands = 16;
    private const int BandMargin = 2;

    private static async Task<T> RenderInBandsAsync<T>(Drawing drawing, int width, int height, double dpiX, double dpiY, Func<RasterImage, T> finish) {
        var count = Math.Max(1, Math.Min(Math.Min(Environment.ProcessorCount, MaxBands), height / MinBandHeight));
        var bandHeight = (height + count - 1) / count;
        var pixels = new byte[width * height * 4];
        var bands = new List<Task<bool>>();
        for (int top = 0; top < height; top += bandHeight) {
            var y = top;
            var rows = Math.Min(bandHeight, height - y);
            bands.Add(StaThread.Run(() => {
                RenderBand(drawing, width, height, y, rows, dpiX, dpiY, pixels);
                return true;
            }));
        }
        await Task.WhenAll(bands).ConfigureAwait(false);
        return await StaThread.Run(() => finish(new RasterImage(width, height, dpiX, dpiY, pixels))).ConfigureAwait(false);
    }

    // Renders rows [y, y + rows) of the image into the matching rows of pixels.
    private static void RenderBand(Drawing drawing, int width, int height, int y, int rows, double dpiX, double dpiY, byte[] pixels) {
        var top = Math.Max(0, y - BandMargin);
        var bottom = Math.Min(height, y + rows + BandMargin);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen()) {
            if (top > 0) {
                context.PushTransform(new TranslateTransform(0d, -top * 96d / dpiY));
            }
            context.DrawDrawing(drawing);
        }
        var bitmap = new RenderTargetBitmap(width, bottom - top, dpiX, dpiY, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.CopyPixels(new Int32Rect(0, y - top, width, rows), pixels, width * 4, y * width * 4);
    }

    /// <summary>Renders on the calling thread.</summary>
    public static RasterImage Render(FrameworkElement element, double dpiX, double dpiY) {
        var width = Math.Max(1, (int)Math.Ceiling(element.ActualWidth * dpiX / 96d));
        var height = Math.Max(1, (int)Math.Ceiling(element.ActualHeight * dpiY / 96d));
        return Render(element, width, height, dpiX, dpiY);
    }

    private static RasterImage Render(Visual visual, int width, int height, double dpiX, double dpiY) {
        var bitmap = new RenderTargetBitmap(width, height, dpiX, dpiY, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);
        return new RasterImage(width, height, dpiX, dpiY, pixels);
    }

    /// <summary>PNG with the original transparency.</summary>
    public byte[] EncodePng() {
        return EncodePng(BitmapSource.Create(Width, Height, DpiX, DpiY, PixelFormats.Pbgra32, null, _pbgra, Width * 4));
    }

    /// <summary>
    /// Clipboard data with the image flattened on white:
    /// "PNG" (kept at its dpi by Office and most apps) and a 24-bit DIB for everything else.
    /// Only these two formats are offered; WPF's automatic conversions are what made copying slow.
    /// The returned function creates a new data object on each call.
    /// </summary>
    public Func<IDataObject> CreateClipboardData() {
        var stride = (Width * 3 + 3) & ~3;
        var bgr = Flatten(stride);
        var png = EncodePng(BitmapSource.Create(Width, Height, DpiX, DpiY, PixelFormats.Bgr24, null, bgr, stride));
        var dib = CreateDib(bgr, stride);

        return () => {
            var data = new DataObject();
            data.SetData("PNG", new MemoryStream(png, writable: false), false);
            data.SetData(DataFormats.Dib, new MemoryStream(dib, writable: false), false);
            return data;
        };
    }

    // Composites premultiplied BGRA over white into 24-bit BGR rows (top-down, 4-byte aligned).
    private byte[] Flatten(int stride) {
        var result = new byte[stride * Height];
        for (int y = 0; y < Height; y++) {
            int s = y * Width * 4, d = y * stride;
            for (int x = 0; x < Width; x++, s += 4, d += 3) {
                var transparency = 255 - _pbgra[s + 3];
                result[d] = (byte)(_pbgra[s] + transparency);
                result[d + 1] = (byte)(_pbgra[s + 1] + transparency);
                result[d + 2] = (byte)(_pbgra[s + 2] + transparency);
            }
        }
        return result;
    }

    // CF_DIB: BITMAPINFOHEADER followed by bottom-up rows.
    private byte[] CreateDib(byte[] bgr, int stride) {
        const int headerSize = 40;
        var dib = new byte[headerSize + bgr.Length];
        using (var writer = new BinaryWriter(new MemoryStream(dib))) {
            writer.Write(headerSize);
            writer.Write(Width);
            writer.Write(Height);
            writer.Write((short)1);  // planes
            writer.Write((short)24); // bits per pixel
            writer.Write(0);         // BI_RGB
            writer.Write(bgr.Length);
            writer.Write((int)Math.Round(DpiX / 0.0254));
            writer.Write((int)Math.Round(DpiY / 0.0254));
            writer.Write(0);
            writer.Write(0);
        }
        for (int y = 0; y < Height; y++) {
            Buffer.BlockCopy(bgr, y * stride, dib, headerSize + (Height - 1 - y) * stride, stride);
        }
        return dib;
    }

    private static byte[] EncodePng(BitmapSource source) {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using (var memory = new MemoryStream()) {
            encoder.Save(memory);
            return memory.ToArray();
        }
    }
}
