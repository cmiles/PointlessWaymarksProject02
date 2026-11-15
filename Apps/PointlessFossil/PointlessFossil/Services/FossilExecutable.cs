using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PointlessFossil.Services;

public static class FossilExecutable
{
    static FossilExecutable()
    {
        try
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                FossilPathAndExecutableName = FindFossilOnWindows();
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                FossilPathAndExecutableName = FindFossilOnLinux();

            IsFossilFound = !string.IsNullOrEmpty(FossilPathAndExecutableName);

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                ProgramInternalFossilExecutableName =
                    Path.Combine(AppContext.BaseDirectory, @"FossilServer\fossil.exe");
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                ProgramInternalFossilExecutableName = Path.Combine(AppContext.BaseDirectory, "FossilServer/fossil");
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    public static string ErrorMessage { get; private set; } = string.Empty;
    public static string FossilPathAndExecutableName { get; } = string.Empty;
    public static bool IsFossilFound { get; private set; }
    public static string ProgramInternalFossilExecutableName { get; } = string.Empty;

    public static string ResolveFossilExecutable()
    {
        if (!string.IsNullOrEmpty(ProgramInternalFossilExecutableName) && File.Exists(ProgramInternalFossilExecutableName))
            return ProgramInternalFossilExecutableName;

        if (!string.IsNullOrEmpty(FossilPathAndExecutableName) && File.Exists(FossilPathAndExecutableName))
            return FossilPathAndExecutableName;

        return "fossil";
    }

    private static string FindFossilOnLinux()
    {
        try
        {
            var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "which",
                    Arguments = "fossil",
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            process.Start();
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();

            if (string.IsNullOrWhiteSpace(output)) return string.Empty;

            return output.Trim();
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string FindFossilOnWindows()
    {
        try
        {
            var pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (string.IsNullOrEmpty(pathEnv)) return string.Empty;

            var fossilPath = pathEnv
                .Split(';')
                .Select(p => p.Trim())
                .Where(p => !string.IsNullOrEmpty(p))
                .Select(p => Path.Combine(p, "fossil.exe"))
                .FirstOrDefault(File.Exists);

            return fossilPath ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }
}
