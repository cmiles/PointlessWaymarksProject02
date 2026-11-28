using System.Diagnostics;
using PwMapLayers.Configuration;
using PwMapLayers.Models;
using Spectre.Console;

namespace PwMapLayers.Services;

public class BasemapService
{
    private static readonly HttpClient Http = new();

    public static async Task EnsurePlanetilerImageAsync(CancellationToken ct = default)
    {
        bool exists = await DockerRunner.ImageExistsAsync("protomaps-basemap-outdoor", ct);
        if (exists) return;

        AnsiConsole.MarkupLine("[cyan]Building protomaps-basemap-outdoor Docker image from source...[/]");
        var dockerfileDir = Path.GetFullPath(@"e:\Code\pwp-04\Apps\PointedHorizons\scripts\planetiler-basemap");

        if (!Directory.Exists(dockerfileDir))
        {
            throw new DirectoryNotFoundException($"Planetiler source directory not found at: {dockerfileDir}");
        }

        var buildArgs = new[] { "build", "-t", "protomaps-basemap-outdoor", dockerfileDir };
        var res = await DockerRunner.RunContainerAsync(
            buildArgs,
            line => AnsiConsole.MarkupLine($"[grey]  docker build:[/] {Markup.Escape(line)}"),
            err => AnsiConsole.MarkupLine($"[grey]  docker build:[/] {Markup.Escape(err)}"),
            ct);

        if (res.ExitCode != 0)
        {
            throw new Exception($"Failed to build protomaps-basemap-outdoor Docker image (exit code {res.ExitCode})");
        }

        AnsiConsole.MarkupLine("[green]✓ protomaps-basemap-outdoor built successfully.[/]");
    }

    public static async Task BuildStateBasemapAsync(
        UsState state,
        AppSettings settings,
        bool overwrite = false,
        CancellationToken ct = default)
    {
        var absOsmDir = Path.GetFullPath(settings.OsmDir);
        var absOutputDir = Path.GetFullPath(settings.OutputDir);

        Directory.CreateDirectory(absOsmDir);
        Directory.CreateDirectory(absOutputDir);

        var outFile = Path.Combine(absOutputDir, $"{state.SnakeCaseName}_basemap.pmtiles");
        if (File.Exists(outFile) && !overwrite)
        {
            AnsiConsole.MarkupLine($"[yellow]  -> {Markup.Escape(state.SnakeCaseName)}_basemap.pmtiles already exists. Skipping (use overwrite to re-generate).[/]");
            return;
        }

        await EnsurePlanetilerImageAsync(ct);

        // Download .osm.pbf if missing
        var pbfPath = Path.Combine(absOsmDir, $"{state.GeofabrikSlug}-latest.osm.pbf");
        if (!File.Exists(pbfPath) || overwrite)
        {
            await DownloadOsmPbfAsync(state, pbfPath, ct);
        }

        AnsiConsole.MarkupLine($"[cyan]Running Planetiler outdoor basemap generator for[/] [bold]{state.Name}[/]...");

        var dockerArgs = new[]
        {
            "run", "--rm",
            "-v", $"{absOsmDir}:/tiles/data",
            "-v", $"{absOutputDir}:/out",
            "protomaps-basemap-outdoor",
            $"--area={state.GeofabrikSlug}",
            $"--output=/out/{state.SnakeCaseName}_basemap.pmtiles",
            $"--bounds={state.BoundingBoxString}",
            "--force"
        };

        var sw = Stopwatch.StartNew();
        var res = await DockerRunner.RunContainerAsync(
            dockerArgs,
            line => AnsiConsole.MarkupLine($"[grey]{Markup.Escape(line)}[/]"),
            err => AnsiConsole.MarkupLine($"[yellow]{Markup.Escape(err)}[/]"),
            ct);

        sw.Stop();
        if (res.ExitCode == 0 && File.Exists(outFile))
        {
            AnsiConsole.MarkupLine($"[green]✓ Basemap generated successfully in {sw.Elapsed:mm\\:ss}:[/] [bold]{Markup.Escape(outFile)}[/]");
        }
        else
        {
            AnsiConsole.MarkupLine($"[red]✗ Basemap generation failed for {Markup.Escape(state.Name)} (Exit Code: {res.ExitCode})[/]");
        }
    }

    private static async Task DownloadOsmPbfAsync(UsState state, string destinationPath, CancellationToken ct)
    {
        AnsiConsole.MarkupLine($"[cyan]Downloading OpenStreetMap extract for {state.Name} from Geofabrik...[/]");

        using var response = await Http.GetAsync(state.GeofabrikUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        var totalBytes = response.Content.Headers.ContentLength ?? -1L;

        await AnsiConsole.Progress()
            .Columns(
                new TaskDescriptionColumn(),
                new ProgressBarColumn(),
                new PercentageColumn(),
                new RemainingTimeColumn(),
                new SpinnerColumn())
            .StartAsync(async ctx =>
            {
                var task = ctx.AddTask($"[green]Downloading {state.GeofabrikSlug}.osm.pbf[/]", maxValue: totalBytes > 0 ? totalBytes : 100);

                await using var stream = await response.Content.ReadAsStreamAsync(ct);
                await using var file = File.Create(destinationPath);

                var buffer = new byte[81920];
                int read;
                long downloaded = 0;

                while ((read = await stream.ReadAsync(buffer, ct)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, read), ct);
                    downloaded += read;
                    if (totalBytes > 0)
                    {
                        task.Value = downloaded;
                    }
                }
            });

        AnsiConsole.MarkupLine($"[green]✓ Downloaded:[/] {Markup.Escape(destinationPath)} ({(new FileInfo(destinationPath).Length / (1024 * 1024)):N0} MB)");
    }
}
