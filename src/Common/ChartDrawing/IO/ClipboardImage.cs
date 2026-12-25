using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;

namespace CompMs.Graphics.IO;

public static class ClipboardImage
{
    /// <summary>
    /// Puts data on the clipboard. Other programs (clipboard history, clipboard managers)
    /// briefly lock the clipboard after every change, so a busy clipboard is retried
    /// instead of failing. A new data object is created for each try.
    /// </summary>
    public static async Task SetAsync(Func<IDataObject> createData) {
        const int retries = 10;
        for (int i = 0; ; i++) {
            try {
                Clipboard.SetDataObject(createData(), copy: true);
                return;
            }
            catch (ExternalException) when (i < retries) {
                await Task.Delay(50);
            }
        }
    }

    /// <summary>Encodes <paramref name="element"/> with <paramref name="encoder"/> and puts it on the clipboard.</summary>
    public static async Task CopyAsync(IElementEncoder encoder, FrameworkElement element) {
        var createData = await encoder.CreateClipboardDataAsync(element);
        await SetAsync(createData);
    }
}
