using System.IO;
using PwMapLayers.Services;
using Spectre.Console;

namespace PwMapLayers.Configuration;

public class SystemDiagnostics
{
    public bool DockerAvailable { get; private set; }
    public bool GdalTippeImageAvailable { get; private set; }
    public bool PlanetilerImageAvailable { get; private set; }
    public long OutputFreeSpaceGb { get; private set; }
    public bool OutputWritable { get; private set; }

    public async Task RunCheckAsync(AppSettings settings, CancellationToken ct = default)
    {
        DockerAvailable = await DockerRunner.IsDockerAvailableAsync(ct);

        if (DockerAvailable)
        {
            GdalTippeImageAvailable = await DockerRunner.ImageExistsAsync("jimmyrocks/gdaltippe:latest", ct);
            PlanetilerImageAvailable = await DockerRunner.ImageExistsAsync("protomaps-basemap-outdoor", ct);
        }

        try
        {
            if (!Directory.Exists(settings.OutputDir))
            {
                Directory.CreateDirectory(settings.OutputDir);
            }

            var root = Path.GetPathRoot(Path.GetFullPath(settings.OutputDir));
            if (!string.IsNullOrEmpty(root))
            {
                var driveInfo = new DriveInfo(root);
                OutputFreeSpaceGb = driveInfo.AvailableFreeSpace / (1024 * 1024 * 1024);
            }

            // Test write
            var testFile = Path.Combine(settings.OutputDir, $".pw_test_{Guid.NewGuid():N}.tmp");
            File.WriteAllText(testFile, "test");
            File.Delete(testFile);
            OutputWritable = true;
        }
        catch
        {
            OutputWritable = false;
        }
    }

    public void RenderSummary(AppSettings settings)
    {
        var table = new Table()
            .Border(TableBorder.Rounded)
            .BorderColor(Color.DarkSlateGray1)
            .Title("[bold cyan]System Prerequisites & Environment[/]");

        table.AddColumn("[bold]Component[/]");
        table.AddColumn("[bold]Status[/]");
        table.AddColumn("[bold]Details[/]");

        // Docker
        if (DockerAvailable)
        {
            table.AddRow("[bold]Docker Daemon[/]", "[green]Running[/]", "Docker engine responsive");
        }
        else
        {
            table.AddRow("[bold]Docker Daemon[/]", "[red]Not Detected[/]", "Start Docker Desktop to generate PMTiles");
        }

        // GDAL/Tippecanoe Image
        if (GdalTippeImageAvailable)
        {
            table.AddRow("GDAL / Tippecanoe", "[green]Ready[/]", "jimmyrocks/gdaltippe:latest");
        }
        else if (DockerAvailable)
        {
            table.AddRow("GDAL / Tippecanoe", "[yellow]Image Missing[/]", "Will pull automatically on first run");
        }
        else
        {
            table.AddRow("GDAL / Tippecanoe", "[grey]Unavailable[/]", "Requires Docker");
        }

        // Planetiler Image
        if (PlanetilerImageAvailable)
        {
            table.AddRow("Planetiler Basemap", "[green]Ready[/]", "protomaps-basemap-outdoor");
        }
        else if (DockerAvailable)
        {
            table.AddRow("Planetiler Basemap", "[yellow]Not Built[/]", "Will build from Dockerfile on first run");
        }
        else
        {
            table.AddRow("Planetiler Basemap", "[grey]Unavailable[/]", "Requires Docker");
        }

        // Output Directory & Disk Space
        var outputDetail = $"{settings.OutputDir} ({OutputFreeSpaceGb} GB free)";
        if (OutputWritable)
        {
            table.AddRow("Output Directory", "[green]Writable[/]", Markup.Escape(outputDetail));
        }
        else
        {
            table.AddRow("Output Directory", "[red]Inaccessible[/]", Markup.Escape(outputDetail));
        }

        AnsiConsole.Write(table);
    }
}
