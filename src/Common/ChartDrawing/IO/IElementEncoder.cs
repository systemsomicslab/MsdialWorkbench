using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;

namespace CompMs.Graphics.IO
{
    public interface IElementEncoder
    {
        void Save(FrameworkElement element, Stream stream);

        object Get(FrameworkElement element);

        /// <summary>
        /// Encodes <paramref name="element"/> as file bytes.
        /// The element is captured before this method returns; the rest may run off the UI thread.
        /// </summary>
        Task<byte[]> EncodeAsync(FrameworkElement element);

        /// <summary>
        /// Prepares clipboard data for <paramref name="element"/>; the result creates a fresh data object per call.
        /// The element is captured before this method returns; the rest may run off the UI thread.
        /// </summary>
        Task<Func<IDataObject>> CreateClipboardDataAsync(FrameworkElement element);
    }
}
