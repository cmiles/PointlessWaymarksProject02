using System.Diagnostics;
using System.Text.Json;
using PointlessFossil.Common;
using PointlessFossil.Services;

namespace PointlessFossil.FossilJson;

public static class FossilJsonHelpers
{
    public static JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static async Task<string> RunJsonCommandlineRequest(string urlSegment, string repositoryDirectory)
    {
        await ThreadSwitcher.ResumeBackgroundAsync();

        if (string.IsNullOrWhiteSpace(urlSegment)) return "Nothing to send to the Json Api?";

        try
        {
            using var process = new Process();
            process.StartInfo = new ProcessStartInfo
            {
                FileName = FossilExecutable.ResolveFossilExecutable(),
                Arguments = $"json {urlSegment}",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = repositoryDirectory
            };
            process.Start();

            var output = await process.StandardOutput.ReadToEndAsync();
            var error = await process.StandardError.ReadToEndAsync();

            await process.WaitForExitAsync();

            if (string.IsNullOrWhiteSpace(output) && !string.IsNullOrWhiteSpace(error))
                output = error;

            return output;
        }
        catch (Exception e)
        {
            return e.ToString();
        }
    }
}

