#nullable enable
using System;
using OpenSilver;

namespace PointedWaymarks.Services
{
    public static class FileDropHelper
    {
        public static void Initialize(Action<string, byte[]> onFileDropped)
        {
            Action<string, string> internalOnFileDropped = (fileName, base64Data) =>
            {
                try
                {
                    byte[] bytes = Convert.FromBase64String(base64Data);
                    onFileDropped?.Invoke(fileName, bytes);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[FileDropHelper] Error decoding dropped file: {ex.Message}");
                }
            };

            string script = @"
                (function(callback) {
                    if (window.__pwFileDropInitialized) return;
                    window.__pwFileDropInitialized = true;

                    window.addEventListener('dragover', function(e) {
                        e.preventDefault();
                        e.stopPropagation();
                    });

                    window.addEventListener('drop', function(e) {
                        e.preventDefault();
                        e.stopPropagation();

                        if (!e.dataTransfer || !e.dataTransfer.files || e.dataTransfer.files.length === 0) return;

                        for (var i = 0; i < e.dataTransfer.files.length; i++) {
                            (function(file) {
                                var reader = new FileReader();
                                reader.onload = function(evt) {
                                    var arrayBuffer = evt.target.result;
                                    var bytes = new Uint8Array(arrayBuffer);
                                    var binary = '';
                                    var len = bytes.byteLength;
                                    for (var j = 0; j < len; j++) {
                                        binary += String.fromCharCode(bytes[j]);
                                    }
                                    var base64 = window.btoa(binary);
                                    callback(file.name, base64);
                                };
                                reader.readAsArrayBuffer(file);
                            })(e.dataTransfer.files[i]);
                        }
                    });
                })($0);
            ";

            try
            {
                Interop.ExecuteJavaScriptVoid(script, internalOnFileDropped);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[FileDropHelper] Init failed: {ex.Message}");
            }
        }
    }
}
