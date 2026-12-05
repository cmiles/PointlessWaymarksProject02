using System.Globalization;
using System.IO.Compression;
using System.Net;
using PwMapLayers.Models;
using Spectre.Console;

namespace PwMapLayers.Services;

public enum DemTileStatus
{
    Downloaded,
    SkippedExisting,
    NoDataOcean,
    Failed
}

public record DemTileDownloadResult(
    string TileKey,
    string DestinationPath,
    DemTileStatus Status,
    long UncompressedBytes = 0,
    string? Message = null);

public static class DemDownloadService
{
    public const double MaxSelectionAreaSqDeg = 100.0;
    public const long Srtm1ByteLength = 3601L * 3601L * 2L; // 25,934,402 bytes (1 arc-second)
    public const long Srtm3ByteLength = 1201L * 1201L * 2L; // 2,884,802 bytes (3 arc-second)

    private const string SkadiBaseUrl = "https://s3.amazonaws.com/elevation-tiles-prod/skadi";

    public static List<string> GetTileKeysForBoundingBox(BoundingBox bbox)
    {
        double s = Math.Min(bbox.MinLat, bbox.MaxLat);
        double n = Math.Max(bbox.MinLat, bbox.MaxLat);
        double w = Math.Min(bbox.MinLon, bbox.MaxLon);
        double e = Math.Max(bbox.MinLon, bbox.MaxLon);

        int minLat = (int)Math.Floor(s + 1e-5);
        int maxLat = (int)Math.Floor(n - 1e-5);
        if (maxLat < minLat) maxLat = minLat;

        int minLon = (int)Math.Floor(w + 1e-5);
        int maxLon = (int)Math.Floor(e - 1e-5);
        if (maxLon < minLon) maxLon = minLon;

        minLat = Math.Clamp(minLat, -89, 89);
        maxLat = Math.Clamp(maxLat, -89, 89);

        var keys = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int lat = maxLat; lat >= minLat; lat--)
        {
            for (int lon = minLon; lon <= maxLon; lon++)
            {
                string key = FormatTileKey(lat, lon);
                if (seen.Add(key))
                {
                    keys.Add(key);
                }
            }
        }

        return keys;
    }

    public static string FormatTileKey(int southLat, int westLon)
    {
        int wrappedLon = ((westLon + 180) % 360 + 360) % 360 - 180;
        char ns = southLat >= 0 ? 'N' : 'S';
        char ew = wrappedLon >= 0 ? 'E' : 'W';
        return string.Format(
            CultureInfo.InvariantCulture,
            "{0}{1:D2}{2}{3:D3}",
            ns,
            Math.Abs(southLat),
            ew,
            Math.Abs(wrappedLon));
    }

    public static string GetSkadiUrl(string tileKey)
    {
        string clean = tileKey.Trim().ToUpperInvariant();
        string latFolder = clean[..3];
        return $"{SkadiBaseUrl}/{latFolder}/{clean}.hgt.gz";
    }

    public static async Task<List<DemTileDownloadResult>> DownloadAndExtractTilesAsync(
        IReadOnlyList<string> tileKeys,
        string destinationDir,
        bool overwriteExisting,
        Action<int, int, DemTileDownloadResult>? onTileCompleted = null,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(destinationDir);

        var results = new List<DemTileDownloadResult>(tileKeys.Count);
        for (int i = 0; i < tileKeys.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var result = await DownloadAndExtractSingleTileAsync(tileKeys[i], destinationDir, overwriteExisting, ct);
            results.Add(result);
            onTileCompleted?.Invoke(i + 1, tileKeys.Count, result);
        }

        return results;
    }

    public static async Task<DemTileDownloadResult> DownloadAndExtractSingleTileAsync(
        string tileKey,
        string destinationDir,
        bool overwriteExisting,
        CancellationToken ct = default)
    {
        string cleanKey = tileKey.Trim().ToUpperInvariant();
        string destHgtPath = Path.Combine(destinationDir, $"{cleanKey}.hgt");

        if (!overwriteExisting && File.Exists(destHgtPath) && new FileInfo(destHgtPath).Length > 0)
        {
            return new DemTileDownloadResult(
                cleanKey,
                destHgtPath,
                DemTileStatus.SkippedExisting,
                new FileInfo(destHgtPath).Length,
                "Already exists");
        }

        string url = GetSkadiUrl(cleanKey);
        string tempDir = Path.Combine(Path.GetTempPath(), "PwMapLayers", "hgt_tmp");
        Directory.CreateDirectory(tempDir);

        string tempGzPath = Path.Combine(tempDir, $"{cleanKey}_{Guid.NewGuid():N}.hgt.gz");
        string tempHgtPath = Path.Combine(tempDir, $"{cleanKey}_{Guid.NewGuid():N}.hgt");

        try
        {
            using var resp = await ResilientDownloader.SharedClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (resp.StatusCode == HttpStatusCode.NotFound)
            {
                return new DemTileDownloadResult(
                    cleanKey,
                    destHgtPath,
                    DemTileStatus.NoDataOcean,
                    0,
                    "No land elevation tile at source (404 / ocean)");
            }

            resp.EnsureSuccessStatusCode();

            await using (var remoteStream = await resp.Content.ReadAsStreamAsync(ct))
            await using (var gzFile = File.Create(tempGzPath))
            {
                await remoteStream.CopyToAsync(gzFile, ct);
            }

            long uncompressedLen;
            await using (var gzRead = File.OpenRead(tempGzPath))
            await using (var gzip = new GZipStream(gzRead, CompressionMode.Decompress))
            await using (var outHgt = File.Create(tempHgtPath))
            {
                await gzip.CopyToAsync(outHgt, ct);
                await outHgt.FlushAsync(ct);
                uncompressedLen = outHgt.Length;
            }

            if (uncompressedLen != Srtm1ByteLength && uncompressedLen != Srtm3ByteLength)
            {
                return new DemTileDownloadResult(
                    cleanKey,
                    destHgtPath,
                    DemTileStatus.Failed,
                    uncompressedLen,
                    $"Unexpected decompressed .hgt size ({uncompressedLen:N0} bytes)");
            }

            if (!overwriteExisting && File.Exists(destHgtPath) && new FileInfo(destHgtPath).Length > 0)
            {
                return new DemTileDownloadResult(
                    cleanKey,
                    destHgtPath,
                    DemTileStatus.SkippedExisting,
                    new FileInfo(destHgtPath).Length,
                    "Already exists");
            }

            Directory.CreateDirectory(destinationDir);
            File.Move(tempHgtPath, destHgtPath, overwrite: overwriteExisting);

            return new DemTileDownloadResult(
                cleanKey,
                destHgtPath,
                DemTileStatus.Downloaded,
                uncompressedLen);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new DemTileDownloadResult(
                cleanKey,
                destHgtPath,
                DemTileStatus.Failed,
                0,
                ex.Message);
        }
        finally
        {
            try { if (File.Exists(tempGzPath)) File.Delete(tempGzPath); } catch { }
            try { if (File.Exists(tempHgtPath)) File.Delete(tempHgtPath); } catch { }
        }
    }
}
