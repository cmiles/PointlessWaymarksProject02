using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using PwMapLayers.Configuration;
using PwMapLayers.Models;
using Spectre.Console;

namespace PwMapLayers.Services;

public class FsTopoService
{
    private const string BaseDataUrl = "https://data.fs.usda.gov/geodata/rastergateway/data3/";

    private static readonly HttpClient Http = new();
    private static List<FsTopoQuad>? _cachedQuads;
    private static string? _cachedQuadsJson;

    private class RawQuadItem
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("block")] public string Block { get; set; } = "";
        [JsonPropertyName("s")] public double S { get; set; }
        [JsonPropertyName("w")] public double W { get; set; }
        [JsonPropertyName("n")] public double N { get; set; }
        [JsonPropertyName("e")] public double E { get; set; }
    }

    public static List<FsTopoQuad> GetAllQuads()
    {
        if (_cachedQuads != null) return _cachedQuads;

        try
        {
            var assembly = Assembly.GetExecutingAssembly();
            using var stream = assembly.GetManifestResourceStream("PwMapLayers.Resources.fstopo_quads.json.gz");
            if (stream != null)
            {
                using var gzip = new GZipStream(stream, CompressionMode.Decompress);
                using var reader = new StreamReader(gzip);
                string json = reader.ReadToEnd();
                _cachedQuadsJson = json;

                var rawList = JsonSerializer.Deserialize<List<RawQuadItem>>(json);
                if (rawList != null)
                {
                    _cachedQuads = rawList.Select(r => new FsTopoQuad(
                        BlockId: r.Block,
                        QuadName: r.Name,
                        FullIdentifier: r.Id,
                        GeoTiffUrl: $"{BaseDataUrl}{r.Block}/fstopo/{r.Id}.tiff",
                        GeoPdfUrl: $"{BaseDataUrl}{r.Block}/fstopo/{r.Id}.pdf",
                        South: r.S,
                        West: r.W,
                        North: r.N,
                        East: r.E
                    )).ToList();

                    return _cachedQuads;
                }
            }
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"[yellow]Warning loading embedded FSTopo index: {Markup.Escape(ex.Message)}[/]");
        }

        _cachedQuads = new List<FsTopoQuad>();
        return _cachedQuads;
    }

    public static string GetQuadsJson()
    {
        if (_cachedQuadsJson != null) return _cachedQuadsJson;
        GetAllQuads();
        return _cachedQuadsJson ?? "[]";
    }

    public static List<FsTopoQuad> SearchQuads(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return [];
        var all = GetAllQuads();
        var q = query.Trim();
        return all
            .Where(x => x.CleanName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                        x.FullIdentifier.Contains(q, StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.CleanName)
            .ToList();
    }

    public static List<FsTopoQuad> GetQuadsInBoundingBox(BoundingBox bbox)
    {
        var all = GetAllQuads();
        return all.Where(q => q.Intersects(bbox)).OrderBy(q => q.CleanName).ToList();
    }

    public static async Task<string> DownloadQuadAsync(
        FsTopoQuad quad,
        bool isTiff,
        string destinationDir,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(destinationDir);

        var url = isTiff ? quad.GeoTiffUrl : quad.GeoPdfUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new InvalidOperationException($"No {(isTiff ? "GeoTIFF" : "GeoPDF")} download URL available for {quad.CleanName}");
        }

        var ext = isTiff ? ".tiff" : ".pdf";
        var fileName = $"{quad.FullIdentifier}{ext}";
        var destFile = Path.Combine(destinationDir, fileName);

        if (File.Exists(destFile) && new FileInfo(destFile).Length > 1000)
        {
            AnsiConsole.MarkupLine($"[grey]  Already downloaded:[/] {Markup.Escape(fileName)}");
            return destFile;
        }

        AnsiConsole.MarkupLine($"[cyan]Downloading {Markup.Escape(fileName)}...[/]");
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        await using var file = File.Create(destFile);
        await stream.CopyToAsync(file, ct);

        AnsiConsole.MarkupLine($"[green]✓ Downloaded:[/] {Markup.Escape(destFile)}");
        return destFile;
    }
}
