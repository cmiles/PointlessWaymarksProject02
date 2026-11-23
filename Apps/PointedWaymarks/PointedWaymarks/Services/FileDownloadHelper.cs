#nullable enable
using System;
using OpenSilver;

namespace PointedWaymarks.Services
{
    public static class FileDownloadHelper
    {
        public static void TriggerBrowserDownload(string fileName, byte[] data, string mimeType = "application/gpx+xml")
        {
            string base64 = Convert.ToBase64String(data);
            string js = $@"
                (function() {{
                    var byteCharacters = atob('{base64}');
                    var byteNumbers = new Array(byteCharacters.length);
                    for (var i = 0; i < byteCharacters.length; i++) {{
                        byteNumbers[i] = byteCharacters.charCodeAt(i);
                    }}
                    var byteArray = new Uint8Array(byteNumbers);
                    var blob = new Blob([byteArray], {{type: '{mimeType}'}});
                    var link = document.createElement('a');
                    link.href = window.URL.createObjectURL(blob);
                    link.download = '{fileName}';
                    document.body.appendChild(link);
                    link.click();
                    document.body.removeChild(link);
                    window.URL.revokeObjectURL(link.href);
                }})();
            ";

            try
            {
                Interop.ExecuteJavaScriptVoid(js);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[FileDownloadHelper] Download trigger failed: {ex.Message}");
            }
        }
    }
}
