using System.Windows;
using OpenSilver;

namespace PointlessFossil.Common;

public static class ClipboardHelper
{
    public static async Task<bool> TextToClipboardIfPossible(string text, object? statusContext = null)
    {
        if (string.IsNullOrEmpty(text))
            return false;

        try
        {
            await Clipboard.SetTextAsync(text);
            return true;
        }
        catch
        {
            try
            {
                Interop.ExecuteJavaScriptVoid(@"
                    if (navigator && navigator.clipboard && navigator.clipboard.writeText) {
                        navigator.clipboard.writeText($0);
                    }
                ", text);
                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ClipboardHelper] Failed: {ex.Message}");
                return false;
            }
        }
    }
}
