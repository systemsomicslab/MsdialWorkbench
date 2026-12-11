using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace CompMs.Graphics.IO
{
    public class CopyImageAsCommand : ICommand
    {
        public static CopyImageAsCommand BitmapInstance { get; } = new CopyImageAsCommand(ImageFormat.Png) { Converter = SetBackgroundConverter.White };

        public static CopyImageAsCommand EmfInstance { get; } = new CopyImageAsCommand(ImageFormat.Emf);

        public CopyImageAsCommand() : this(ImageFormat.Png) {

        }

        private CopyImageAsCommand(ImageFormat format) {
            Format = format;
            Formatter = new NoneFormatter();
            Converter = NoneVisualConverter.Instance;
        }

        public ImageFormat Format { get; set; }
        public IElementFormatter Formatter { get; set; }
        public IVisualConverter Converter { get; set; }

#pragma warning disable 67
        public event EventHandler CanExecuteChanged;
#pragma warning restore 67

        public bool CanExecute(object parameter) {
            return true;
        }

        public async void Execute(object parameter) {
            if (parameter is FrameworkElement element) {
                var encoder = GetEncoder(Format);
                Task copying;
                using (await Formatter.Format(element)) {
                    // Captures the element here; rendering continues after the formatter is undone.
                    copying = ClipboardImage.CopyAsync(encoder, Converter.Convert(element));
                }
                await copying;
            }
        }

        private IElementEncoder GetEncoder(ImageFormat format) {
            switch (format) {
                case ImageFormat.Png:
                    return new PngEncoder();
                case ImageFormat.Emf:
                default:
                    return new EmfEncoder();
            }
        }
    }
}
