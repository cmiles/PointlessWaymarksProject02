using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenSilver;
using PointedHorizons.Models;

namespace PointedHorizons.Services;

public class SyncUploadResult
{
    public bool Success { get; set; }
    public bool IsOffline { get; set; }
    public string? ErrorMessage { get; set; }
}

public class DropboxPendingItem
{
    public string LocalPath { get; set; } = string.Empty;
    public string DropboxPath { get; set; } = string.Empty;
    public bool Overwrite { get; set; } = true;
    public DateTime QueuedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Service providing Dropbox file synchronization for GPS tracks, waypoints, and hourly pings.
/// Incorporates a circuit breaker and battery-saving offline guards to prevent battery drain
/// when offline or when Dropbox is unreachable.
/// </summary>
public static class DropboxSyncService
{
    private const string DropboxUploadUrl = "https://content.dropboxapi.com/2/files/upload";
    private const string DropboxAccountUrl = "https://api.dropboxapi.com/2/users/get_current_account";
    private const string DropboxTokenUrl = "https://api.dropboxapi.com/oauth2/token";

    private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(25) };
    private static readonly object _lock = new();

    private static bool _initialized;
    private static bool _isCircuitBreakerTripped;
    private static DateTime _circuitBreakerTrippedTime = DateTime.MinValue;
    private static readonly List<DropboxPendingItem> _pendingQueue = [];

    public static int OAuthPort { get; set; } = 42475;
    public static string OAuthRedirectUri => $"http://127.0.0.1:{OAuthPort}/oauth/callback";

    public static event EventHandler? ConfigurationChanged;
    public static event EventHandler<string>? SyncStatusChanged;

    public static string? AccessToken { get; private set; }
    public static string? RefreshToken { get; private set; }
    public static string? AppKey { get; set; }
    public static string? AccountInfo { get; private set; }
    public static bool AutoSyncTracksAndWaypoints { get; set; } = true;
    public static bool AutoSyncHourlyPings { get; set; } = true;
    public static bool AutoSync
    {
        get => AutoSyncTracksAndWaypoints || AutoSyncHourlyPings;
        set
        {
            AutoSyncTracksAndWaypoints = value;
            AutoSyncHourlyPings = value;
        }
    }

    public static bool IsConfigured => !string.IsNullOrWhiteSpace(AccessToken);
    public static bool IsCircuitBreakerTripped => _isCircuitBreakerTripped;
    public static DateTime? LastSyncUtc { get; private set; }
    public static string LastStatusMessage { get; private set; } = "";
    public static int PendingCount
    {
        get
        {
            lock (_lock)
            {
                return _pendingQueue.Count;
            }
        }
    }

    /// <summary>
    /// Initializes DropboxSyncService settings, cached queue, and attaches network connectivity listeners.
    /// </summary>
    public static void Initialize()
    {
        lock (_lock)
        {
            if (_initialized) return;
            _initialized = true;

            try
            {
                AccessToken = AppSettingsService.LoadDropboxAccessToken();
                RefreshToken = AppSettingsService.LoadDropboxRefreshToken();
                AppKey = AppSettingsService.LoadDropboxAppKey();
                AccountInfo = AppSettingsService.LoadDropboxAccountInfo();
                AutoSyncTracksAndWaypoints = AppSettingsService.LoadDropboxSyncTracksWaypoints();
                AutoSyncHourlyPings = AppSettingsService.LoadDropboxSyncPings();
                OAuthPort = AppSettingsService.LoadDropboxOAuthPort();

                var savedPending = AppSettingsService.LoadDropboxPendingQueue();
                if (savedPending != null)
                {
                    foreach (var s in savedPending)
                    {
                        try
                        {
                            var item = JsonSerializer.Deserialize<DropboxPendingItem>(s);
                            if (item != null && !string.IsNullOrEmpty(item.LocalPath))
                            {
                                _pendingQueue.Add(item);
                            }
                        }
                        catch { }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[DropboxSyncService] Initialize error: {ex.Message}");
            }
        }

        // Attach JavaScript online listener to reset circuit breaker and flush queue when reconnected
        AttachOnlineEventListener();
    }

    private static void AttachOnlineEventListener()
    {
        try
        {
            Action onOnline = () =>
            {
                Debug.WriteLine("[DropboxSyncService] Network online event detected. Resetting circuit breaker.");
                _isCircuitBreakerTripped = false;
                UpdateStatus("Connected to internet. Resuming sync...");

                _ = Task.Run(async () =>
                {
                    await Task.Delay(1500); // Allow network sockets to settle
                    await ProcessPendingQueueAsync();
                });
            };

            Interop.ExecuteJavaScriptVoid(@"
                (function(onOnlineCb) {
                    if (window._phDropboxOnlineListenerAttached) return;
                    window._phDropboxOnlineListenerAttached = true;
                    window.addEventListener('online', function() {
                        if (onOnlineCb) onOnlineCb();
                    });
                })($0);
            ", onOnline);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[DropboxSyncService] Error attaching online listener: {ex.Message}");
        }
    }

    /// <summary>
    /// Checks whether the device currently reports active internet connectivity.
    /// Uses native .NET network interface check on desktop/mobile to avoid JS interop thread issues.
    /// </summary>
    public static bool IsOnline()
    {
        try
        {
            if (!OperatingSystem.IsBrowser())
            {
                return System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable();
            }

            object? val = Interop.ExecuteJavaScript("navigator.onLine !== false");
            if (val is bool b) return b;
            if (val is string s && bool.TryParse(s, out var parsed)) return parsed;
            return true;
        }
        catch
        {
            return true;
        }
    }

    #region OAuth 2.0 PKCE Flow

    private static string GenerateCodeVerifier()
    {
        var bytes = new byte[32];
        using var rng = RandomNumberGenerator.Create();
        rng.GetBytes(bytes);
        return Base64UrlEncode(bytes);
    }

    private static string GenerateCodeChallenge(string codeVerifier)
    {
        using var sha256 = SHA256.Create();
        var hash = sha256.ComputeHash(Encoding.ASCII.GetBytes(codeVerifier));
        return Base64UrlEncode(hash);
    }

    private static string Base64UrlEncode(byte[] input)
    {
        return Convert.ToBase64String(input)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public static void OpenBrowser(string url)
    {
        try
        {
            if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                return;
            }
        }
        catch { }

        try
        {
            Interop.ExecuteJavaScriptVoid("window.open($0, '_blank')", url);
        }
        catch { }
    }

    /// <summary>
    /// Starts the 1-click OAuth 2.0 PKCE flow with a temporary local loopback listener.
    /// Opens the user's default browser, intercepts the OAuth authorization code,
    /// and exchanges it for an access token and refresh token without copying or pasting.
    /// </summary>
    public static async Task<SyncUploadResult> StartOAuthPkceFlowAsync(string? customAppKey = null)
    {
        Initialize();

        var appKey = !string.IsNullOrWhiteSpace(customAppKey)
            ? customAppKey.Trim()
            : (!string.IsNullOrWhiteSpace(AppKey) ? AppKey.Trim() : null);

        if (string.IsNullOrWhiteSpace(appKey))
        {
            return new SyncUploadResult
            {
                Success = false,
                ErrorMessage = "Please enter your Dropbox App Key (Client ID) first."
            };
        }

        if (OperatingSystem.IsBrowser())
        {
            var authUrlWeb = $"https://www.dropbox.com/oauth2/authorize?client_id={Uri.EscapeDataString(appKey)}&response_type=token&redirect_uri={Uri.EscapeDataString(OAuthRedirectUri)}";
            OpenBrowser(authUrlWeb);
            return new SyncUploadResult
            {
                Success = false,
                ErrorMessage = "In browser mode, please copy and paste the generated token into the Access Token box."
            };
        }

        var verifier = GenerateCodeVerifier();
        var challenge = GenerateCodeChallenge(verifier);

        HttpListener listener;
        try
        {
            listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{OAuthPort}/");
            listener.Start();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[DropboxSyncService] Error starting OAuth listener on port {OAuthPort}: {ex.Message}");
            return new SyncUploadResult
            {
                Success = false,
                ErrorMessage = $"Could not start local callback listener on port {OAuthPort}: {ex.Message}. You can use manual token entry instead."
            };
        }

        const string scopes = "account_info.read files.content.write files.content.read";
        var authUrl = $"https://www.dropbox.com/oauth2/authorize" +
                      $"?client_id={Uri.EscapeDataString(appKey)}" +
                      $"&response_type=code" +
                      $"&token_access_type=offline" +
                      $"&code_challenge={Uri.EscapeDataString(challenge)}" +
                      $"&code_challenge_method=S256" +
                      $"&redirect_uri={Uri.EscapeDataString(OAuthRedirectUri)}" +
                      $"&scope={Uri.EscapeDataString(scopes)}";

        Debug.WriteLine($"[DropboxSyncService] Launching browser OAuth: {authUrl}");
        OpenBrowser(authUrl);

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        HttpListenerContext context;
        try
        {
            var getContextTask = listener.GetContextAsync();
            var completedTask = await Task.WhenAny(getContextTask, Task.Delay(Timeout.Infinite, cts.Token));
            if (completedTask != getContextTask)
            {
                try { listener.Stop(); } catch { }
                try { listener.Close(); } catch { }
                return new SyncUploadResult
                {
                    Success = false,
                    ErrorMessage = "Dropbox authorization timed out after 3 minutes."
                };
            }
            context = await getContextTask;
        }
        catch (Exception ex)
        {
            try { listener.Stop(); } catch { }
            try { listener.Close(); } catch { }
            return new SyncUploadResult
            {
                Success = false,
                ErrorMessage = $"Authorization cancelled or failed: {ex.Message}"
            };
        }

        // Parse query string for code or error
        var query = context.Request.QueryString;
        var code = query["code"];
        var error = query["error_description"] ?? query["error"];

        try
        {
            var responseHtml = string.IsNullOrEmpty(error) && !string.IsNullOrEmpty(code)
                ? GetSuccessHtml()
                : GetErrorHtml(error ?? "Authorization was denied or incomplete.");
            var responseBytes = Encoding.UTF8.GetBytes(responseHtml);
            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.ContentLength64 = responseBytes.Length;
            await context.Response.OutputStream.WriteAsync(responseBytes);
            context.Response.OutputStream.Close();
        }
        catch { }

        try { listener.Stop(); } catch { }
        try { listener.Close(); } catch { }

        if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(code))
        {
            return new SyncUploadResult
            {
                Success = false,
                ErrorMessage = error ?? "Authorization code was not returned by Dropbox."
            };
        }

        // Exchange authorization code for tokens
        return await ExchangeAuthCodeForTokensAsync(code, verifier, appKey, OAuthRedirectUri);
    }

    private static async Task<SyncUploadResult> ExchangeAuthCodeForTokensAsync(string code, string verifier, string appKey, string redirectUri)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, DropboxTokenUrl);
            var pairs = new List<KeyValuePair<string, string>>
            {
                new("client_id", appKey),
                new("grant_type", "authorization_code"),
                new("code", code),
                new("code_verifier", verifier),
                new("redirect_uri", redirectUri)
            };
            req.Content = new FormUrlEncodedContent(pairs);

            using var resp = await _httpClient.SendAsync(req);
            var content = await resp.Content.ReadAsStringAsync();

            if (resp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(content);
                var root = doc.RootElement;
                var accessToken = root.TryGetProperty("access_token", out var at) ? at.GetString() : null;
                var refreshToken = root.TryGetProperty("refresh_token", out var rt) ? rt.GetString() : null;
                var scope = root.TryGetProperty("scope", out var sc) ? sc.GetString() : null;

                if (!string.IsNullOrEmpty(scope) && !scope.Contains("files.content.write"))
                {
                    var scopeWarning = "Warning: The authorization granted by Dropbox does not include 'files.content.write'. In the Dropbox App Console under Permissions, check 'files.content.write', click Submit, then re-authorize.";
                    AppErrorLogService.LogError("Dropbox", scopeWarning, $"Granted scopes: {scope}");
                }

                if (string.IsNullOrWhiteSpace(accessToken))
                {
                    AppErrorLogService.LogError("Dropbox", "Dropbox OAuth response did not include an access token.", content);
                    return new SyncUploadResult { Success = false, ErrorMessage = "Dropbox response did not include an access token." };
                }

                // Connect and verify account
                return await ConnectWithTokenAsync(accessToken, refreshToken, appKey);
            }
            else
            {
                var parsedError = ParseDropboxError(content, resp.StatusCode);
                AppErrorLogService.LogError("Dropbox", $"OAuth token exchange failed: {parsedError}", content);
                return new SyncUploadResult
                {
                    Success = false,
                    ErrorMessage = $"Token exchange failed ({resp.StatusCode}): {parsedError}"
                };
            }
        }
        catch (Exception ex)
        {
            AppErrorLogService.LogError("Dropbox", $"Error exchanging authorization code: {ex.Message}", ex);
            return new SyncUploadResult
            {
                Success = false,
                ErrorMessage = $"Error exchanging authorization code: {ex.Message}"
            };
        }
    }

    private static string GetSuccessHtml()
    {
        return @"<!DOCTYPE html>
<html>
<head>
    <meta charset='utf-8'>
    <title>PointedHorizons - Dropbox Connected</title>
    <style>
        body { font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif; background: #0f172a; color: #f8fafc; display: flex; align-items: center; justify-content: center; height: 100vh; margin: 0; }
        .card { background: #1e293b; border: 1px solid #334155; border-radius: 16px; padding: 36px 40px; text-align: center; max-width: 440px; box-shadow: 0 10px 25px rgba(0,0,0,0.4); }
        .icon { font-size: 52px; margin-bottom: 12px; }
        h1 { font-size: 22px; margin: 0 0 10px 0; color: #38bdf8; }
        p { font-size: 14px; color: #94a3b8; line-height: 1.5; margin: 0 0 16px 0; }
        .badge { display: inline-block; background: #065f46; color: #6ee7b7; padding: 4px 12px; border-radius: 9999px; font-size: 12px; font-weight: 600; margin-bottom: 12px; }
    </style>
</head>
<body>
    <div class='card'>
        <div class='icon'>☁️</div>
        <div class='badge'>✓ Authorized</div>
        <h1>Connected to Dropbox!</h1>
        <p>PointedHorizons has been authorized successfully. You can close this browser window and return to the application.</p>
    </div>
    <script>setTimeout(function() { window.close(); }, 3000);</script>
</body>
</html>";
    }

    private static string GetErrorHtml(string error)
    {
        return $@"<!DOCTYPE html>
<html>
<head>
    <meta charset='utf-8'>
    <title>PointedHorizons - Dropbox Error</title>
    <style>
        body {{ font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif; background: #0f172a; color: #f8fafc; display: flex; align-items: center; justify-content: center; height: 100vh; margin: 0; }}
        .card {{ background: #1e293b; border: 1px solid #334155; border-radius: 16px; padding: 36px 40px; text-align: center; max-width: 440px; box-shadow: 0 10px 25px rgba(0,0,0,0.4); }}
        .icon {{ font-size: 52px; margin-bottom: 12px; }}
        h1 {{ font-size: 22px; margin: 0 0 10px 0; color: #ef4444; }}
        p {{ font-size: 14px; color: #94a3b8; line-height: 1.5; margin: 0 0 16px 0; }}
    </style>
</head>
<body>
    <div class='card'>
        <div class='icon'>⚠️</div>
        <h1>Authorization Failed</h1>
        <p>{WebUtility.HtmlEncode(error)}</p>
    </div>
</body>
</html>";
    }

    #endregion

    /// <summary>
    /// Connects to Dropbox using a supplied Access Token, verifies it against the account endpoint,
    /// retrieves the account display name and email, and saves credentials persistently.
    /// </summary>
    public static async Task<SyncUploadResult> ConnectWithTokenAsync(string token, string? refreshToken = null, string? appKey = null)
    {
        Initialize();

        if (string.IsNullOrWhiteSpace(token))
        {
            return new SyncUploadResult { Success = false, ErrorMessage = "Access token cannot be empty." };
        }

        var trimmedToken = token.Trim();
        var trimmedRefresh = string.IsNullOrWhiteSpace(refreshToken) ? null : refreshToken.Trim();
        var trimmedKey = string.IsNullOrWhiteSpace(appKey) ? null : appKey.Trim();

        try
        {
            UpdateStatus("Verifying Dropbox account...");

            using var req = new HttpRequestMessage(HttpMethod.Post, DropboxAccountUrl);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", trimmedToken);
            req.Content = new StringContent("null", Encoding.UTF8, "application/json");

            using var resp = await _httpClient.SendAsync(req);
            var content = await resp.Content.ReadAsStringAsync();

            if (resp.IsSuccessStatusCode)
            {
                string accountDesc = "Dropbox Account";
                try
                {
                    using var doc = JsonDocument.Parse(content);
                    var root = doc.RootElement;
                    string name = "";
                    if (root.TryGetProperty("name", out var nameProp) && nameProp.TryGetProperty("display_name", out var disp))
                    {
                        name = disp.GetString() ?? "";
                    }
                    string email = "";
                    if (root.TryGetProperty("email", out var emailProp))
                    {
                        email = emailProp.GetString() ?? "";
                    }

                    if (!string.IsNullOrEmpty(email) && !string.IsNullOrEmpty(name))
                    {
                        accountDesc = $"{name} ({email})";
                    }
                    else if (!string.IsNullOrEmpty(email))
                    {
                        accountDesc = email;
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[DropboxSyncService] Account parse exception: {ex.Message}");
                }

                lock (_lock)
                {
                    AccessToken = trimmedToken;
                    RefreshToken = trimmedRefresh;
                    AppKey = trimmedKey;
                    AccountInfo = accountDesc;
                    _isCircuitBreakerTripped = false;
                }

                AppSettingsService.SaveDropboxAccessToken(trimmedToken);
                AppSettingsService.SaveDropboxRefreshToken(trimmedRefresh);
                AppSettingsService.SaveDropboxAppKey(trimmedKey);
                AppSettingsService.SaveDropboxAccountInfo(accountDesc);

                UpdateStatus($"Connected as {accountDesc}");
                ConfigurationChanged?.Invoke(null, EventArgs.Empty);

                // Flush pending queue on successful connect
                _ = Task.Run(() => ProcessPendingQueueAsync());

                return new SyncUploadResult { Success = true };
            }
            else
            {
                var parsedError = ParseDropboxError(content, resp.StatusCode);
                AppErrorLogService.LogError("Dropbox", $"Account verification failed: {parsedError}", content);
                return new SyncUploadResult
                {
                    Success = false,
                    ErrorMessage = $"Dropbox authorization failed ({resp.StatusCode}): {parsedError}"
                };
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[DropboxSyncService] Connect exception: {ex.Message}");
            AppErrorLogService.LogError("Dropbox", $"Network error connecting to Dropbox: {ex.Message}", ex);
            return new SyncUploadResult
            {
                Success = false,
                ErrorMessage = $"Network error connecting to Dropbox: {ex.Message}"
            };
        }
    }

    /// <summary>
    /// Disconnects the current Dropbox account and clears saved tokens and queue.
    /// </summary>
    public static void Disconnect()
    {
        lock (_lock)
        {
            AccessToken = null;
            RefreshToken = null;
            AppKey = null;
            AccountInfo = null;
            _isCircuitBreakerTripped = false;
            _pendingQueue.Clear();
        }

        AppSettingsService.SaveDropboxAccessToken(null);
        AppSettingsService.SaveDropboxRefreshToken(null);
        AppSettingsService.SaveDropboxAppKey(null);
        AppSettingsService.SaveDropboxAccountInfo(null);
        AppSettingsService.SaveDropboxPendingQueue([]);

        UpdateStatus("Disconnected from Dropbox");
        ConfigurationChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// Queues or immediately uploads a newly recorded track file to the /Tracks/ folder in Dropbox.
    /// </summary>
    public static async Task<SyncUploadResult> EnqueueOrUploadTrackAsync(string localFilePath)
    {
        Initialize();
        if (!IsConfigured || !AutoSyncTracksAndWaypoints) return new SyncUploadResult { Success = false, ErrorMessage = "Dropbox auto-sync for tracks and waypoints is disabled or not configured." };

        var fileName = Path.GetFileName(localFilePath);
        var dropboxPath = $"/Tracks/{fileName}";
        return await EnqueueOrUploadFileAsync(localFilePath, dropboxPath, overwrite: false);
    }

    /// <summary>
    /// Queues or immediately uploads the default waypoints file (waypoints.gpx) to the root of the Dropbox app folder.
    /// </summary>
    public static async Task<SyncUploadResult> EnqueueOrUploadWaypointsAsync(string localFilePath)
    {
        Initialize();
        if (!IsConfigured || !AutoSyncTracksAndWaypoints) return new SyncUploadResult { Success = false, ErrorMessage = "Dropbox auto-sync for tracks and waypoints is disabled or not configured." };

        return await EnqueueOrUploadFileAsync(localFilePath, "/waypoints.gpx", overwrite: true);
    }

    /// <summary>
    /// Queues or immediately uploads the hourly GPS ping file (PointedHorizonsPing.gpx) to the root of the Dropbox app folder.
    /// </summary>
    public static async Task<SyncUploadResult> EnqueueOrUploadPingAsync(string localFilePath)
    {
        Initialize();
        if (!IsConfigured || !AutoSyncHourlyPings) return new SyncUploadResult { Success = false, ErrorMessage = "Dropbox auto-sync for hourly pings is disabled or not configured." };

        return await EnqueueOrUploadFileAsync(localFilePath, "/" + GpsPingService.PingFileName, overwrite: true);
    }

    /// <summary>
    /// General method to upload or queue a file with battery/offline safety guards.
    /// </summary>
    public static async Task<SyncUploadResult> EnqueueOrUploadFileAsync(string localFilePath, string dropboxPath, bool overwrite = true)
    {
        Initialize();

        if (!IsConfigured)
        {
            return new SyncUploadResult { Success = false, ErrorMessage = "Dropbox not configured." };
        }

        // 1. Offline or circuit breaker tripped: do not wake up radio or waste battery.
        if (!IsOnline() || _isCircuitBreakerTripped)
        {
            QueuePending(localFilePath, dropboxPath, overwrite);
            return new SyncUploadResult
            {
                Success = false,
                IsOffline = true,
                ErrorMessage = _isCircuitBreakerTripped
                    ? "Dropbox temporarily unreachable. Queued for sync when connectivity is restored."
                    : "Device is offline. Queued for sync when online."
            };
        }

        // 2. Online and healthy: attempt upload
        var result = await UploadFileAsync(localFilePath, dropboxPath, overwrite);
        if (!result.Success && (result.IsOffline || _isCircuitBreakerTripped))
        {
            QueuePending(localFilePath, dropboxPath, overwrite);
        }

        return result;
    }

    /// <summary>
    /// Manually forces an upload of a specific track or GPS file from the tracks manager.
    /// Resets the circuit breaker to allow manual user retries.
    /// </summary>
    public static async Task<SyncUploadResult> UploadTrackFileAsync(TrackFileInfo track)
    {
        Initialize();

        if (!IsConfigured)
        {
            return new SyncUploadResult { Success = false, ErrorMessage = "Dropbox is not configured. Configure it in Options." };
        }

        // Manual user trigger resets circuit breaker
        _isCircuitBreakerTripped = false;

        string targetDropboxPath;
        var fileName = track.FileName;
        if (fileName.Equals("waypoints.gpx", StringComparison.OrdinalIgnoreCase))
        {
            targetDropboxPath = "/waypoints.gpx";
        }
        else if (fileName.Equals("PointedHorizonsPing.gpx", StringComparison.OrdinalIgnoreCase))
        {
            targetDropboxPath = "/PointedHorizonsPing.gpx";
        }
        else
        {
            targetDropboxPath = $"/Tracks/{fileName}";
        }

        if (!string.IsNullOrEmpty(track.FilePath) && File.Exists(track.FilePath))
        {
            return await UploadFileAsync(track.FilePath, targetDropboxPath, overwrite: true);
        }

        // In-memory track fallback: if file isn't on disk, export or load track points
        try
        {
            var fullTrack = await TrackStorageService.GetTrackByIdAsync(track.Id);
            if (fullTrack != null && fullTrack.Points.Count > 0)
            {
                var gpxDir = OfflineDataService.GpxDirectory;
                var exportedPath = await TrackParserService.ExportRecordedTrackToGpxAsync(fullTrack, gpxDir);
                if (File.Exists(exportedPath))
                {
                    return await UploadFileAsync(exportedPath, targetDropboxPath, overwrite: true);
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[DropboxSyncService] UploadTrackFileAsync memory export failed: {ex.Message}");
        }

        return new SyncUploadResult { Success = false, ErrorMessage = "Track file not found on disk." };
    }

    /// <summary>
    /// Uploads a file directly to Dropbox REST API v2 files/upload endpoint.
    /// </summary>
    public static async Task<SyncUploadResult> UploadFileAsync(string localFilePath, string dropboxPath, bool overwrite = true)
    {
        Initialize();

        if (!IsConfigured)
        {
            return new SyncUploadResult { Success = false, ErrorMessage = "Dropbox not configured." };
        }

        if (!File.Exists(localFilePath))
        {
            return new SyncUploadResult { Success = false, ErrorMessage = $"Local file not found: {localFilePath}" };
        }

        if (!IsOnline())
        {
            return new SyncUploadResult { Success = false, IsOffline = true, ErrorMessage = "Device is offline." };
        }

        byte[] fileBytes;
        try
        {
            fileBytes = await File.ReadAllBytesAsync(localFilePath);
        }
        catch (Exception ex)
        {
            return new SyncUploadResult { Success = false, ErrorMessage = $"Cannot read local file: {ex.Message}" };
        }

        return await UploadBytesCoreAsync(fileBytes, dropboxPath, overwrite, localFilePath);
    }

    private static async Task<SyncUploadResult> UploadBytesCoreAsync(byte[] fileBytes, string dropboxPath, bool overwrite, string? sourceLocalPath = null, int retryCount = 0)
    {
        // Dropbox paths must start with a leading slash
        var normalizedPath = dropboxPath.StartsWith('/') ? dropboxPath : "/" + dropboxPath;

        // Build Dropbox-API-Arg JSON header
        var argObj = new
        {
            path = normalizedPath,
            mode = overwrite ? "overwrite" : "add",
            autorename = false,
            mute = true,
            strict_conflict = false
        };
        var argJson = JsonSerializer.Serialize(argObj);

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, DropboxUploadUrl);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", AccessToken);
            req.Headers.Add("Dropbox-API-Arg", argJson);
            req.Content = new ByteArrayContent(fileBytes);
            req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

            using var resp = await _httpClient.SendAsync(req);
            var content = await resp.Content.ReadAsStringAsync();

            if (resp.IsSuccessStatusCode)
            {
                LastSyncUtc = DateTime.UtcNow;
                _isCircuitBreakerTripped = false;
                var fileName = Path.GetFileName(normalizedPath);
                UpdateStatus($"✓ Synced {fileName} to Dropbox at {DateTime.Now:HH:mm:ss}");

                // Remove from pending queue if present
                if (!string.IsNullOrEmpty(sourceLocalPath))
                {
                    RemoveFromPendingQueue(sourceLocalPath, normalizedPath);
                }

                return new SyncUploadResult { Success = true };
            }
            else if (resp.StatusCode == HttpStatusCode.Unauthorized)
            {
                // If the error is missing_scope, refreshing will NOT help - it is a permanent scope misconfiguration
                if (content.Contains("missing_scope") || content.Contains("files.content.write"))
                {
                    var permError = ParseDropboxError(content, resp.StatusCode);
                    TripCircuitBreaker(permError);
                    AppErrorLogService.LogError("Dropbox", $"Upload permission error: {permError}", content);
                    return new SyncUploadResult { Success = false, ErrorMessage = permError };
                }

                // Attempt token refresh if refresh token available (maximum 1 retry to prevent infinite loops)
                if (retryCount == 0)
                {
                    var refreshed = await TryRefreshTokenAsync();
                    if (refreshed)
                    {
                        // Retry upload once with refreshed token
                        return await UploadBytesCoreAsync(fileBytes, dropboxPath, overwrite, sourceLocalPath, retryCount: 1);
                    }
                }

                var msg = "Dropbox authentication expired (401). Please reconnect in Options.";
                TripCircuitBreaker(msg);
                AppErrorLogService.LogError("Dropbox", msg, content);
                return new SyncUploadResult { Success = false, ErrorMessage = msg };
            }
            else if (resp.StatusCode == (HttpStatusCode)429 || ((int)resp.StatusCode >= 500 && (int)resp.StatusCode <= 599))
            {
                var msg = $"Dropbox server error ({resp.StatusCode}). Upload paused to save battery.";
                TripCircuitBreaker(msg);
                AppErrorLogService.LogError("Dropbox", msg, content);
                return new SyncUploadResult { Success = false, ErrorMessage = msg };
            }
            else
            {
                var parsedError = ParseDropboxError(content, resp.StatusCode);
                TripCircuitBreaker(parsedError);
                AppErrorLogService.LogError("Dropbox", $"Upload failed for '{dropboxPath}': {parsedError}", content);
                return new SyncUploadResult
                {
                    Success = false,
                    ErrorMessage = parsedError
                };
            }
        }
        catch (HttpRequestException ex)
        {
            var msg = $"Network error during upload of '{dropboxPath}': {ex.Message}";
            TripCircuitBreaker(msg);
            AppErrorLogService.LogError("Dropbox", msg, ex);
            return new SyncUploadResult { Success = false, IsOffline = true, ErrorMessage = ex.Message };
        }
        catch (TaskCanceledException ex)
        {
            var msg = $"Upload timed out for '{dropboxPath}': {ex.Message}";
            TripCircuitBreaker(msg);
            AppErrorLogService.LogError("Dropbox", msg, ex);
            return new SyncUploadResult { Success = false, IsOffline = true, ErrorMessage = "Upload timed out." };
        }
        catch (Exception ex)
        {
            var msg = $"Unexpected error during upload of '{dropboxPath}': {ex.Message}";
            TripCircuitBreaker(msg);
            AppErrorLogService.LogError("Dropbox", msg, ex);
            return new SyncUploadResult { Success = false, ErrorMessage = ex.Message };
        }
    }

    /// <summary>
    /// Parses Dropbox API error JSON and extracts human-readable error descriptions.
    /// Specifically detects missing permissions like 'files.content.write'.
    /// </summary>
    private static string ParseDropboxError(string jsonContent, HttpStatusCode statusCode)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonContent);
            var root = doc.RootElement;

            if (root.TryGetProperty("user_message", out var userMsg) &&
                userMsg.TryGetProperty("text", out var textProp))
            {
                var text = textProp.GetString();
                if (!string.IsNullOrWhiteSpace(text)) return text.Trim();
            }

            if (jsonContent.Contains("missing_scope") || jsonContent.Contains("files.content.write"))
            {
                return "Dropbox app lacks 'files.content.write' permission. In your Dropbox App Console under Permissions, check 'files.content.write', click Submit, then re-authorize in Options.";
            }

            if (root.TryGetProperty("error_summary", out var summaryProp))
            {
                var summary = summaryProp.GetString();
                if (!string.IsNullOrWhiteSpace(summary)) return summary.Trim();
            }
        }
        catch { }

        if (jsonContent.Contains("files.content.write"))
        {
            return "Dropbox app lacks 'files.content.write' permission. In your Dropbox App Console under Permissions, check 'files.content.write', click Submit, then re-authorize in Options.";
        }

        return $"Dropbox API error ({statusCode}): {jsonContent}";
    }

    private static async Task<bool> TryRefreshTokenAsync()
    {
        if (string.IsNullOrWhiteSpace(RefreshToken) || string.IsNullOrWhiteSpace(AppKey))
        {
            return false;
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, DropboxTokenUrl);
            var pairs = new List<KeyValuePair<string, string>>
            {
                new("grant_type", "refresh_token"),
                new("refresh_token", RefreshToken),
                new("client_id", AppKey)
            };
            req.Content = new FormUrlEncodedContent(pairs);

            using var resp = await _httpClient.SendAsync(req);
            if (resp.IsSuccessStatusCode)
            {
                var json = await resp.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("access_token", out var tokenProp))
                {
                    var newToken = tokenProp.GetString();
                    if (!string.IsNullOrEmpty(newToken))
                    {
                        AccessToken = newToken;
                        AppSettingsService.SaveDropboxAccessToken(newToken);
                        _isCircuitBreakerTripped = false;
                        return true;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[DropboxSyncService] Token refresh failed: {ex.Message}");
        }

        return false;
    }

    private static void TripCircuitBreaker(string reason)
    {
        _isCircuitBreakerTripped = true;
        _circuitBreakerTrippedTime = DateTime.UtcNow;
        Debug.WriteLine($"[DropboxSyncService] Circuit breaker tripped: {reason}. Uploads suspended to save battery.");
        UpdateStatus(reason);
    }

    private static void QueuePending(string localPath, string dropboxPath, bool overwrite)
    {
        lock (_lock)
        {
            // Avoid duplicate items in queue
            var existing = _pendingQueue.FirstOrDefault(p =>
                p.LocalPath.Equals(localPath, StringComparison.OrdinalIgnoreCase) &&
                p.DropboxPath.Equals(dropboxPath, StringComparison.OrdinalIgnoreCase));

            if (existing != null)
            {
                existing.QueuedAtUtc = DateTime.UtcNow;
                existing.Overwrite = overwrite;
            }
            else
            {
                _pendingQueue.Add(new DropboxPendingItem
                {
                    LocalPath = localPath,
                    DropboxPath = dropboxPath,
                    Overwrite = overwrite,
                    QueuedAtUtc = DateTime.UtcNow
                });
            }

            SaveQueueToSettings();
        }

        UpdateStatus($"Offline. {PendingCount} item(s) queued for sync.");
    }

    private static void RemoveFromPendingQueue(string localPath, string dropboxPath)
    {
        lock (_lock)
        {
            _pendingQueue.RemoveAll(p =>
                p.LocalPath.Equals(localPath, StringComparison.OrdinalIgnoreCase) &&
                p.DropboxPath.Equals(dropboxPath, StringComparison.OrdinalIgnoreCase));
            SaveQueueToSettings();
        }
    }

    private static void SaveQueueToSettings()
    {
        try
        {
            var strings = _pendingQueue.Select(p => JsonSerializer.Serialize(p)).ToList();
            AppSettingsService.SaveDropboxPendingQueue(strings);
        }
        catch { }
    }

    /// <summary>
    /// Processes all queued pending uploads sequentially. Aborts if device goes offline or errors occur.
    /// </summary>
    public static async Task<SyncUploadResult> ProcessPendingQueueAsync(bool forceAll = false)
    {
        Initialize();
        if (!IsConfigured) return new SyncUploadResult { Success = false, ErrorMessage = "Dropbox not configured." };

        if (forceAll)
        {
            _isCircuitBreakerTripped = false;
        }

        if (!IsOnline() || _isCircuitBreakerTripped)
        {
            return new SyncUploadResult
            {
                Success = false,
                IsOffline = !IsOnline(),
                ErrorMessage = _isCircuitBreakerTripped
                    ? "Dropbox temporarily unreachable or circuit breaker tripped."
                    : "Device is offline."
            };
        }

        List<DropboxPendingItem> toProcess;
        lock (_lock)
        {
            toProcess = [.. _pendingQueue];
        }

        int successCount = 0;
        SyncUploadResult? lastFailure = null;

        foreach (var item in toProcess)
        {
            if (!IsOnline() || _isCircuitBreakerTripped)
            {
                break;
            }

            if (!File.Exists(item.LocalPath))
            {
                RemoveFromPendingQueue(item.LocalPath, item.DropboxPath);
                continue;
            }

            var res = await UploadFileAsync(item.LocalPath, item.DropboxPath, item.Overwrite);
            if (res.Success)
            {
                successCount++;
            }
            else
            {
                lastFailure = res;
                AppErrorLogService.LogError("Dropbox", $"Pending sync failed for '{item.DropboxPath}': {res.ErrorMessage}");
                break;
            }
        }

        if (forceAll)
        {
            // Also ensure default waypoints and ping file are synced if they exist and respective sync is enabled
            try
            {
                var gpxDir = OfflineDataService.GpxDirectory;
                if (AutoSyncTracksAndWaypoints)
                {
                    var waypointsPath = Path.Combine(gpxDir, "waypoints.gpx");
                    if (File.Exists(waypointsPath))
                    {
                        var res = await UploadFileAsync(waypointsPath, "/waypoints.gpx", overwrite: true);
                        if (!res.Success && lastFailure == null) lastFailure = res;
                    }
                }

                if (AutoSyncHourlyPings)
                {
                    var pingPath = Path.Combine(gpxDir, "PointedHorizonsPing.gpx");
                    if (File.Exists(pingPath))
                    {
                        var res = await UploadFileAsync(pingPath, "/PointedHorizonsPing.gpx", overwrite: true);
                        if (!res.Success && lastFailure == null) lastFailure = res;
                    }
                }
            }
            catch (Exception ex)
            {
                AppErrorLogService.LogError("Dropbox", $"Force sync error: {ex.Message}", ex);
            }
        }

        if (lastFailure != null && !lastFailure.Success)
        {
            return lastFailure;
        }

        if (successCount > 0)
        {
            UpdateStatus($"Synced {successCount} pending file(s) to Dropbox.");
        }

        return new SyncUploadResult { Success = true };
    }

    private static void UpdateStatus(string message)
    {
        LastStatusMessage = message;
        SyncStatusChanged?.Invoke(null, message);
    }
}
