using OpenSilver;

namespace PointlessFossil.Services;

/// <summary>
/// Provides cross-platform folder picker dialog support across Photino (desktop) and WebAssembly (browser).
/// </summary>
public static class FolderPickerService
{
    public static Func<string, Task<string?>>? CustomFolderPickerHandler { get; set; }

    public static async Task<string?> PickFolderAsync(string initialPath = "")
    {
        if (CustomFolderPickerHandler != null)
        {
            try
            {
                var customResult = await CustomFolderPickerHandler(initialPath);
                if (!string.IsNullOrWhiteSpace(customResult))
                {
                    return customResult;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[FolderPickerService] Custom handler error: {ex.Message}");
            }
        }

        // Web / Browser fallback prompt
        try
        {
            object? jsPromptResult = Interop.ExecuteJavaScript(@"
                prompt('Enter local or server Fossil repository folder path:', $0) || ''
            ", initialPath ?? string.Empty);

            var str = jsPromptResult?.ToString();
            if (!string.IsNullOrWhiteSpace(str))
            {
                return str.Trim();
            }
        }
        catch { }

        return null;
    }
}
