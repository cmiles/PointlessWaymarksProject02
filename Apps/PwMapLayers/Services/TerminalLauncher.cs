using System.Diagnostics;

namespace PwMapLayers.Services;

public static class TerminalLauncher
{
    public const string InWindowFlag = "--in-window";
    public const string DirectFlag = "--direct";

    public static bool EnsureRunningInDedicatedWindow(string[] args)
    {
        // If already in a dedicated window or user explicitly requested direct execution in current shell
        if (args.Contains(InWindowFlag, StringComparer.OrdinalIgnoreCase) ||
            args.Contains(DirectFlag, StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        var processPath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(processPath) || !File.Exists(processPath))
        {
            return true;
        }

        var forwardedArgs = args.Where(a => !a.Equals(InWindowFlag, StringComparison.OrdinalIgnoreCase)).ToList();
        forwardedArgs.Add(InWindowFlag);
        var forwardedString = string.Join(" ", forwardedArgs.Select(a => $"\"{a}\""));

        // Check if Windows Terminal (wt.exe) is available
        bool wtAvailable = false;
        try
        {
            using var check = Process.Start(new ProcessStartInfo
            {
                FileName = "where.exe",
                Arguments = "wt.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true
            });
            check?.WaitForExit(1000);
            wtAvailable = check?.ExitCode == 0;
        }
        catch { }

        bool launched = false;
        if (wtAvailable)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "wt.exe",
                    Arguments = $"-w new --title \"PW Map Layers\" \"{processPath}\" {forwardedString}",
                    UseShellExecute = true
                };
                var p = Process.Start(psi);
                if (p != null) launched = true;
            }
            catch
            {
                launched = false;
            }
        }

        // Fallback to cmd.exe /c start "PwMapLayers" if Windows Terminal wasn't launched
        if (!launched)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c start \"PW Map Layers\" \"{processPath}\" {forwardedString}",
                    UseShellExecute = true,
                    CreateNoWindow = true
                };
                Process.Start(psi);
                launched = true;
            }
            catch
            {
                launched = false;
            }
        }

        // Return false if successfully launched in a separate window (telling parent to exit)
        return !launched;
    }
}
