using System.Runtime.InteropServices;
using System.Windows;

namespace PdfEditor.App.Services;

public interface IClipboardService
{
    /// <summary>Puts text on the clipboard. Returns false when another app holds the clipboard.</summary>
    bool SetText(string text);
}

public sealed class ClipboardService : IClipboardService
{
    public bool SetText(string text)
    {
        try
        {
            Clipboard.SetDataObject(text, copy: true);
            return true;
        }
        catch (COMException)
        {
            return false;
        }
    }
}
