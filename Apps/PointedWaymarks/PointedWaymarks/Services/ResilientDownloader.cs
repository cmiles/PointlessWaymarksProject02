#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace PointedWaymarks.Services
{
    /// <summary>
    /// Resilient, high-performance file downloader supporting multi-connection parallel chunking,
    /// automatic Range resumption, read idle timeouts, retry with exponential backoff, and SHA-1 verification.
    /// </summary>
    public static class ResilientDownloader
    {
        private const int BufferSize = 262144; // 256 KB buffer for high-throughput I/O
        private const int ReadIdleTimeoutSeconds = 40; // Timeout for individual stream read stalls
        private const int MaxRetriesPerPart = 5;
        private const long MinParallelDownloadSize = 4 * 1024 * 1024; // 4 MB threshold for parallel chunking

        private static readonly Lazy<HttpClient> _sharedClient = new(CreateOptimizedHttpClient);

        public static HttpClient SharedClient => _sharedClient.Value;

        private static HttpClient CreateOptimizedHttpClient()
        {
            HttpMessageHandler handler;
            try
            {
                handler = new SocketsHttpHandler
                {
                    ConnectTimeout = TimeSpan.FromSeconds(20),
                    PooledConnectionLifetime = TimeSpan.FromMinutes(10),
                    PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
                    ResponseDrainTimeout = TimeSpan.FromSeconds(10),
                    EnableMultipleHttp2Connections = true
                };
            }
            catch
            {
                handler = new HttpClientHandler();
            }

            return new HttpClient(handler, disposeHandler: true)
            {
                Timeout = Timeout.InfiniteTimeSpan // Infinite whole-request timeout; per-read idle timeouts protect individual operations
            };
        }

        /// <summary>
        /// Downloads a file with parallel range acceleration (when supported), resumable retries, and SHA-1 integrity check.
        /// </summary>
        public static async Task DownloadFileAsync(
            string url,
            string targetFilePath,
            string? expectedSha1 = null,
            IProgress<(long bytesDownloaded, long totalBytes, double percent)>? progress = null,
            Action<string>? statusCallback = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(url))
                throw new ArgumentException("Download URL cannot be empty.", nameof(url));
            if (string.IsNullOrWhiteSpace(targetFilePath))
                throw new ArgumentException("Target file path cannot be empty.", nameof(targetFilePath));

            var targetDir = Path.GetDirectoryName(targetFilePath);
            if (!string.IsNullOrEmpty(targetDir) && !Directory.Exists(targetDir))
            {
                Directory.CreateDirectory(targetDir);
            }

            // 1. Fast path: check if fully downloaded file already exists and matches expected SHA-1
            if (File.Exists(targetFilePath) && !string.IsNullOrWhiteSpace(expectedSha1))
            {
                try
                {
                    statusCallback?.Invoke("Checking existing file integrity...");
                    var isMatch = await VerifySha1Async(targetFilePath, expectedSha1, cancellationToken);
                    if (isMatch)
                    {
                        var len = new FileInfo(targetFilePath).Length;
                        progress?.Report((len, len, 100.0));
                        statusCallback?.Invoke("File already downloaded and verified.");
                        return;
                    }
                }
                catch
                {
                    // If integrity check fails, proceed to re-download
                }
            }

            statusCallback?.Invoke("Connecting to update server...");

            // 2. Probe server for Range support, total size, and ETag
            var probe = await ProbeServerAsync(url, cancellationToken);

            var totalBytes = probe.TotalBytes;
            var supportsRange = probe.SupportsRange;
            var etag = probe.ETag;

            // 3. Select download strategy
            if (supportsRange && totalBytes >= MinParallelDownloadSize)
            {
                try
                {
                    await DownloadParallelAsync(url, targetFilePath, totalBytes, etag, progress, statusCallback, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[ResilientDownloader] Parallel download encountered error ({ex.Message}), falling back to single stream...");
                    statusCallback?.Invoke("Retrying download with single stream...");
                    await DownloadSingleStreamAsync(url, targetFilePath, totalBytes, etag, progress, statusCallback, cancellationToken);
                }
            }
            else
            {
                await DownloadSingleStreamAsync(url, targetFilePath, totalBytes, etag, progress, statusCallback, cancellationToken);
            }

            // 4. SHA-1 Checksum Verification
            if (!string.IsNullOrWhiteSpace(expectedSha1))
            {
                statusCallback?.Invoke("Verifying package integrity (SHA-1)...");
                var isValid = await VerifySha1Async(targetFilePath, expectedSha1, cancellationToken);
                if (!isValid)
                {
                    try { File.Delete(targetFilePath); } catch { }
                    throw new InvalidOperationException("Package checksum verification failed. The downloaded file may be corrupted.");
                }
            }

            statusCallback?.Invoke("Download verified successfully.");
        }

        private record ServerProbeResult(bool SupportsRange, long TotalBytes, string? ETag);

        private static async Task<ServerProbeResult> ProbeServerAsync(string url, CancellationToken cancellationToken)
        {
            var client = SharedClient;
            try
            {
                using var probeReq = new HttpRequestMessage(HttpMethod.Get, url);
                probeReq.Headers.Range = new RangeHeaderValue(0, 0);

                using var probeResp = await client.SendAsync(probeReq, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                var etag = probeResp.Headers.ETag?.Tag;

                if (probeResp.StatusCode == HttpStatusCode.PartialContent)
                {
                    var totalBytes = probeResp.Content.Headers.ContentRange?.Length ?? -1L;
                    if (totalBytes <= 0 && probeResp.Content.Headers.ContentRange != null)
                    {
                        var crStr = probeResp.Content.Headers.ContentRange.ToString();
                        var slashIdx = crStr.LastIndexOf('/');
                        if (slashIdx >= 0 && long.TryParse(crStr.Substring(slashIdx + 1).Trim(), out var parsedLen))
                        {
                            totalBytes = parsedLen;
                        }
                    }
                    return new ServerProbeResult(true, totalBytes, etag);
                }

                if (probeResp.IsSuccessStatusCode)
                {
                    var totalBytes = probeResp.Content.Headers.ContentLength ?? -1L;
                    var acceptRanges = probeResp.Headers.AcceptRanges.Any(r => string.Equals(r, "bytes", StringComparison.OrdinalIgnoreCase));
                    return new ServerProbeResult(acceptRanges, totalBytes, etag);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ResilientDownloader] Probe error: {ex.Message}");
            }

            // Fallback probe via HEAD
            try
            {
                using var headReq = new HttpRequestMessage(HttpMethod.Head, url);
                using var headResp = await client.SendAsync(headReq, cancellationToken);
                var totalBytes = headResp.Content.Headers.ContentLength ?? -1L;
                var acceptRanges = headResp.Headers.AcceptRanges.Any(r => string.Equals(r, "bytes", StringComparison.OrdinalIgnoreCase));
                var etag = headResp.Headers.ETag?.Tag;
                return new ServerProbeResult(acceptRanges, totalBytes, etag);
            }
            catch
            {
                return new ServerProbeResult(false, -1L, null);
            }
        }

        /// <summary>
        /// Accelerated parallel multi-connection download with per-part resumption and dynamic speed reporting.
        /// </summary>
        private static async Task DownloadParallelAsync(
            string url,
            string targetFilePath,
            long totalBytes,
            string? etag,
            IProgress<(long bytesDownloaded, long totalBytes, double percent)>? progress,
            Action<string>? statusCallback,
            CancellationToken cancellationToken)
        {
            var chunkCount = totalBytes >= 30 * 1024 * 1024 ? 4 : (totalBytes >= 10 * 1024 * 1024 ? 3 : 2);
            statusCallback?.Invoke($"Downloading package ({totalBytes / (1024.0 * 1024.0):F1} MB with {chunkCount} parallel streams)...");

            var chunkSize = (long)Math.Ceiling((double)totalBytes / chunkCount);
            var partProgress = new long[chunkCount];
            var partTasks = new Task[chunkCount];
            var partPaths = new string[chunkCount];

            var sw = Stopwatch.StartNew();
            var lastReportTime = DateTime.UtcNow;
            long lastReportBytes = 0;
            double smoothedSpeed = 0;

            void ReportAggregatedProgress(bool force = false)
            {
                var now = DateTime.UtcNow;
                var elapsedMs = (now - lastReportTime).TotalMilliseconds;
                if (!force && elapsedMs < 200) return;

                long totalRead = 0;
                for (int i = 0; i < chunkCount; i++)
                {
                    totalRead += Interlocked.Read(ref partProgress[i]);
                }

                if (totalRead > totalBytes) totalRead = totalBytes;

                var bytesDelta = totalRead - lastReportBytes;
                if (elapsedMs > 0 && bytesDelta > 0)
                {
                    var instantSpeed = bytesDelta / (elapsedMs / 1000.0);
                    smoothedSpeed = smoothedSpeed <= 0 ? instantSpeed : (smoothedSpeed * 0.7 + instantSpeed * 0.3);
                }

                lastReportBytes = totalRead;
                lastReportTime = now;

                var percent = totalBytes > 0 ? (totalRead / (double)totalBytes * 100.0) : 0.0;
                progress?.Report((totalRead, totalBytes, percent));

                if (smoothedSpeed > 0 && totalBytes > totalRead)
                {
                    var remainingBytes = totalBytes - totalRead;
                    var secondsRemaining = (int)Math.Ceiling(remainingBytes / smoothedSpeed);
                    var speedStr = FormatSpeed(smoothedSpeed);
                    var timeStr = FormatRemainingTime(secondsRemaining);
                    statusCallback?.Invoke($"Downloading ({totalBytes / (1024.0 * 1024.0):F1} MB) • {speedStr} • {timeStr}");
                }
            }

            for (int i = 0; i < chunkCount; i++)
            {
                var partIndex = i;
                var partStart = partIndex * chunkSize;
                var partEnd = Math.Min((partIndex + 1) * chunkSize - 1, totalBytes - 1);
                var partPath = $"{targetFilePath}.part{partIndex}";
                partPaths[partIndex] = partPath;

                partTasks[partIndex] = Task.Run(async () =>
                {
                    await DownloadPartWithRetryAsync(
                        url,
                        partPath,
                        partStart,
                        partEnd,
                        etag,
                        bytesReadDelta =>
                        {
                            Interlocked.Add(ref partProgress[partIndex], bytesReadDelta);
                            ReportAggregatedProgress();
                        },
                        statusCallback,
                        partIndex,
                        chunkCount,
                        cancellationToken);
                }, cancellationToken);
            }

            await Task.WhenAll(partTasks);
            ReportAggregatedProgress(force: true);

            // Combine part files into final target
            statusCallback?.Invoke("Combining downloaded parts...");
            var tempMergePath = $"{targetFilePath}.merging";
            try
            {
                await using (var finalStream = new FileStream(tempMergePath, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, useAsync: true))
                {
                    for (int i = 0; i < chunkCount; i++)
                    {
                        var pPath = partPaths[i];
                        await using (var pStream = new FileStream(pPath, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true))
                        {
                            await pStream.CopyToAsync(finalStream, BufferSize, cancellationToken);
                        }
                    }
                    await finalStream.FlushAsync(cancellationToken);
                }

                if (File.Exists(targetFilePath))
                {
                    try { File.Delete(targetFilePath); } catch { }
                }
                File.Move(tempMergePath, targetFilePath);

                // Clean up part files
                for (int i = 0; i < chunkCount; i++)
                {
                    try { File.Delete(partPaths[i]); } catch { }
                }
            }
            finally
            {
                if (File.Exists(tempMergePath))
                {
                    try { File.Delete(tempMergePath); } catch { }
                }
            }
        }

        private static async Task DownloadPartWithRetryAsync(
            string url,
            string partPath,
            long partStart,
            long partEnd,
            string? etag,
            Action<long> onBytesRead,
            Action<string>? statusCallback,
            int partIndex,
            int totalParts,
            CancellationToken cancellationToken)
        {
            var expectedPartBytes = partEnd - partStart + 1;
            var client = SharedClient;

            for (int attempt = 1; attempt <= MaxRetriesPerPart; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                long existingBytes = 0;
                if (File.Exists(partPath))
                {
                    existingBytes = new FileInfo(partPath).Length;
                    if (existingBytes == expectedPartBytes)
                    {
                        // Part already fully downloaded
                        onBytesRead(existingBytes);
                        return;
                    }

                    if (existingBytes > expectedPartBytes)
                    {
                        // Corrupt or oversized, reset
                        try { File.Delete(partPath); } catch { }
                        existingBytes = 0;
                    }
                    else if (attempt == 1 && existingBytes > 0)
                    {
                        onBytesRead(existingBytes);
                    }
                }

                var currentStart = partStart + existingBytes;
                if (currentStart > partEnd) return;

                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, url);
                    req.Headers.Range = new RangeHeaderValue(currentStart, partEnd);
                    if (!string.IsNullOrEmpty(etag) && EntityTagHeaderValue.TryParse(etag, out var parsedEtag))
                    {
                        req.Headers.IfRange = new RangeConditionHeaderValue(parsedEtag);
                    }

                    using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

                    if (resp.StatusCode != HttpStatusCode.PartialContent && resp.StatusCode != HttpStatusCode.OK)
                    {
                        resp.EnsureSuccessStatusCode();
                    }

                    var fileMode = (existingBytes > 0 && resp.StatusCode == HttpStatusCode.PartialContent)
                        ? FileMode.Append
                        : FileMode.Create;

                    if (fileMode == FileMode.Create && existingBytes > 0)
                    {
                        onBytesRead(-existingBytes); // undo previous credit
                        existingBytes = 0;
                    }

                    await using (var stream = await resp.Content.ReadAsStreamAsync(cancellationToken))
                    await using (var fs = new FileStream(partPath, fileMode, FileAccess.Write, FileShare.Read, BufferSize, useAsync: true))
                    {
                        var buffer = new byte[BufferSize];
                        while (true)
                        {
                            cancellationToken.ThrowIfCancellationRequested();

                            // Protect each individual read with an activity idle timeout
                            using var readCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                            readCts.CancelAfter(TimeSpan.FromSeconds(ReadIdleTimeoutSeconds));

                            int read;
                            try
                            {
                                read = await stream.ReadAsync(buffer, 0, buffer.Length, readCts.Token);
                            }
                            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                            {
                                throw new TimeoutException($"Stream read stalled for {ReadIdleTimeoutSeconds}s on part {partIndex + 1}.");
                            }

                            if (read <= 0) break;

                            await fs.WriteAsync(buffer, 0, read, cancellationToken);
                            onBytesRead(read);
                        }

                        await fs.FlushAsync(cancellationToken);
                    }

                    return; // Part completed successfully
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[ResilientDownloader] Part {partIndex + 1}/{totalParts} attempt {attempt} failed: {ex.Message}");
                    if (attempt >= MaxRetriesPerPart)
                    {
                        throw new IOException($"Failed to download part {partIndex + 1} after {MaxRetriesPerPart} attempts: {ex.Message}", ex);
                    }

                    var backoffMs = Math.Min(1000 * attempt, 4000);
                    await Task.Delay(backoffMs, cancellationToken);
                }
            }
        }

        /// <summary>
        /// Single-stream download with Range resumption, read idle timeouts, and exponential backoff retry.
        /// </summary>
        private static async Task DownloadSingleStreamAsync(
            string url,
            string targetFilePath,
            long totalBytes,
            string? etag,
            IProgress<(long bytesDownloaded, long totalBytes, double percent)>? progress,
            Action<string>? statusCallback,
            CancellationToken cancellationToken)
        {
            var tempPath = $"{targetFilePath}.download";
            var client = SharedClient;

            var sw = Stopwatch.StartNew();
            var lastReportTime = DateTime.UtcNow;
            long lastReportBytes = 0;
            double smoothedSpeed = 0;

            for (int attempt = 1; attempt <= MaxRetriesPerPart; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                long existingBytes = 0;
                if (File.Exists(tempPath))
                {
                    existingBytes = new FileInfo(tempPath).Length;
                    if (totalBytes > 0 && existingBytes > totalBytes)
                    {
                        try { File.Delete(tempPath); } catch { }
                        existingBytes = 0;
                    }
                }

                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, url);
                    if (existingBytes > 0)
                    {
                        req.Headers.Range = new RangeHeaderValue(existingBytes, null);
                        if (!string.IsNullOrEmpty(etag) && EntityTagHeaderValue.TryParse(etag, out var parsedEtag))
                        {
                            req.Headers.IfRange = new RangeConditionHeaderValue(parsedEtag);
                        }
                    }

                    using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

                    if (resp.StatusCode != HttpStatusCode.PartialContent && resp.StatusCode != HttpStatusCode.OK)
                    {
                        resp.EnsureSuccessStatusCode();
                    }

                    if (totalBytes <= 0 && resp.Content.Headers.ContentLength.HasValue)
                    {
                        totalBytes = resp.Content.Headers.ContentLength.Value + existingBytes;
                    }

                    var isAppend = existingBytes > 0 && resp.StatusCode == HttpStatusCode.PartialContent;
                    if (!isAppend && existingBytes > 0)
                    {
                        existingBytes = 0;
                    }

                    statusCallback?.Invoke(totalBytes > 0
                        ? $"Downloading ({totalBytes / (1024.0 * 1024.0):F1} MB)..."
                        : "Downloading...");

                    long totalRead = existingBytes;

                    await using (var stream = await resp.Content.ReadAsStreamAsync(cancellationToken))
                    await using (var fs = new FileStream(tempPath, isAppend ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, BufferSize, useAsync: true))
                    {
                        var buffer = new byte[BufferSize];

                        while (true)
                        {
                            cancellationToken.ThrowIfCancellationRequested();

                            using var readCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                            readCts.CancelAfter(TimeSpan.FromSeconds(ReadIdleTimeoutSeconds));

                            int read;
                            try
                            {
                                read = await stream.ReadAsync(buffer, 0, buffer.Length, readCts.Token);
                            }
                            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                            {
                                throw new TimeoutException($"Stream read stalled for {ReadIdleTimeoutSeconds}s.");
                            }

                            if (read <= 0) break;

                            await fs.WriteAsync(buffer, 0, read, cancellationToken);
                            totalRead += read;

                            // Speed & progress calculations throttled to every 200ms
                            var now = DateTime.UtcNow;
                            var elapsedMs = (now - lastReportTime).TotalMilliseconds;
                            if (elapsedMs >= 200)
                            {
                                var bytesDelta = totalRead - lastReportBytes;
                                if (bytesDelta > 0)
                                {
                                    var instantSpeed = bytesDelta / (elapsedMs / 1000.0);
                                    smoothedSpeed = smoothedSpeed <= 0 ? instantSpeed : (smoothedSpeed * 0.7 + instantSpeed * 0.3);
                                }

                                lastReportBytes = totalRead;
                                lastReportTime = now;

                                var percent = totalBytes > 0 ? (totalRead / (double)totalBytes * 100.0) : 0.0;
                                progress?.Report((totalRead, totalBytes, percent));

                                if (smoothedSpeed > 0 && totalBytes > totalRead)
                                {
                                    var remainingBytes = totalBytes - totalRead;
                                    var secondsRemaining = (int)Math.Ceiling(remainingBytes / smoothedSpeed);
                                    var speedStr = FormatSpeed(smoothedSpeed);
                                    var timeStr = FormatRemainingTime(secondsRemaining);
                                    statusCallback?.Invoke($"Downloading ({totalBytes / (1024.0 * 1024.0):F1} MB) • {speedStr} • {timeStr}");
                                }
                            }
                        }

                        await fs.FlushAsync(cancellationToken);
                    }

                    if (File.Exists(targetFilePath))
                    {
                        try { File.Delete(targetFilePath); } catch { }
                    }
                    File.Move(tempPath, targetFilePath);
                    progress?.Report((totalRead, totalBytes, 100.0));
                    return;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[ResilientDownloader] Single-stream attempt {attempt} failed: {ex.Message}");
                    if (attempt >= MaxRetriesPerPart)
                    {
                        throw new IOException($"Download failed after {MaxRetriesPerPart} attempts: {ex.Message}", ex);
                    }

                    var backoffMs = Math.Min(1000 * attempt, 4000);
                    statusCallback?.Invoke($"Network connection paused, resuming (attempt {attempt + 1} of {MaxRetriesPerPart})...");
                    await Task.Delay(backoffMs, cancellationToken);
                }
            }
        }

        public static async Task<bool> VerifySha1Async(string filePath, string expectedSha1, CancellationToken cancellationToken)
        {
            if (!File.Exists(filePath) || string.IsNullOrWhiteSpace(expectedSha1)) return false;

            using var sha1 = SHA1.Create();
            await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true);
            var hashBytes = await sha1.ComputeHashAsync(fs, cancellationToken);
            var calculatedHex = BitConverter.ToString(hashBytes).Replace("-", "").ToUpperInvariant();
            var cleanExpected = expectedSha1.Replace("-", "").Trim().ToUpperInvariant();

            return string.Equals(calculatedHex, cleanExpected, StringComparison.OrdinalIgnoreCase);
        }

        private static string FormatSpeed(double bytesPerSecond)
        {
            if (bytesPerSecond >= 1024 * 1024)
            {
                return $"{bytesPerSecond / (1024.0 * 1024.0):F1} MB/s";
            }
            return $"{bytesPerSecond / 1024.0:F0} KB/s";
        }

        private static string FormatRemainingTime(int totalSeconds)
        {
            if (totalSeconds <= 0) return "finishing...";
            if (totalSeconds < 60) return $"{totalSeconds}s remaining";
            var minutes = totalSeconds / 60;
            var seconds = totalSeconds % 60;
            return $"{minutes}m {seconds:D2}s remaining";
        }
    }
}

