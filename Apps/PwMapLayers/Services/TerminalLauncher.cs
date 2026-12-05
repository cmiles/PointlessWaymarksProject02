using System.Diagnostics;

namespace PwMapLayers.Services;

public static class TerminalLauncher
{
    public const string InWindowFlag = "--in-window";
    public const string DirectFlag = "--direct";
    public const int DefaultColumns = 120;
    public const int DefaultRows = 42;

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
                    Arguments = $"-w new --size {DefaultColumns},{DefaultRows} --title \"PW Map Layers\" \"{processPath}\" {forwardedString}",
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

    /// <summary>
    /// Ensures classic conhost console windows are tall/wide enough to display the full first screen.
    /// Windows Terminal ignores Win32 console resize calls and is sized at launch via <c>wt.exe --size</c>.
    /// </summary>
    public static void EnsureMinimumWindowSize(int minWidth = DefaultColumns, int minHeight = DefaultRows)
    {
        if (!OperatingSystem.IsWindows() || Console.IsOutputRedirected)
        {
            return;
        }

        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WT_SESSION")))
        {
            return;
        }

        try
        {
            int maxW = Console.LargestWindowWidth;
            int maxH = Console.LargestWindowHeight;
            if (maxW <= 0 || maxH <= 0)
            {
                return;
            }

            int targetW = Math.Min(Math.Max(Console.WindowWidth, minWidth), maxW);
            int targetH = Math.Min(Math.Max(Console.WindowHeight, minHeight), maxH);

            if (targetW > Console.WindowWidth || targetH > Console.WindowHeight)
            {
                int bufW = Math.Max(Console.BufferWidth, targetW);
                int bufH = Math.Max(Console.BufferHeight, targetH);
                if (bufW != Console.BufferWidth || bufH != Console.BufferHeight)
                {
                    Console.SetBufferSize(bufW, bufH);
                }

                Console.SetWindowSize(targetW, targetH);
            }
        }
        catch
        {
            // Ignore resize failures on unsupported or constrained console hosts
        }
    }
}
