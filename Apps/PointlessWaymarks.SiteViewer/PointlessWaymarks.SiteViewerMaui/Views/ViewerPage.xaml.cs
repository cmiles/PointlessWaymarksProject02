using System.Net.Http;
using PointlessWaymarks.SiteViewerMaui.Services;
using PointlessWaymarks.SiteViewerMaui.ViewModels;

#if ANDROID
using AndroidContent = global::Android.Content;
using AndroidOS = global::Android.OS;
using AndroidProvider = global::Android.Provider;
using AndroidViews = global::Android.Views;
using AndroidWebkit = global::Android.Webkit;
#endif

namespace PointlessWaymarks.SiteViewerMaui.Views;

public partial class ViewerPage : ContentPage, IViewerControl
{
    private static readonly HttpClient SharedHttpClient = new();
    private readonly ViewerViewModel _viewModel;
    private bool _platformReady;

#if ANDROID
    private AndroidWebkit.WebView? _platformWebView;
#endif

    public ViewerPage()
    {
        InitializeComponent();

        _viewModel = ServiceHelper.GetService<ViewerViewModel>();
        _viewModel.AttachControl(this);
        BindingContext = _viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        var ready = await _viewModel.InitializeAsync();
        if (!ready)
        {
            await Shell.Current.DisplayAlertAsync("Cannot Open", "The selected connection could not be loaded.", "OK");
            await Shell.Current.GoToAsync("..");
            return;
        }

        SetupPlatformWebView();
    }

    private void SetupPlatformWebView()
    {
        if (_platformReady) return;

#if ANDROID
        if (Web.Handler?.PlatformView is not AndroidWebkit.WebView platformView) return;
        if (_viewModel.ContentService is null) return;

        _platformWebView = platformView;

        var settings = platformView.Settings;
        settings.JavaScriptEnabled = true;
        settings.DomStorageEnabled = true;
        settings.BuiltInZoomControls = true;
        settings.DisplayZoomControls = false;
        settings.SetSupportZoom(true);

        platformView.LongClickable = true;
        platformView.LongClick += OnPlatformWebViewLongClick;

        platformView.SetWebViewClient(new S3WebViewClient(
            _viewModel.ContentService,
            _viewModel.SiteDomain,
            _viewModel.VirtualHostName,
            address => Dispatcher.Dispatch(() => _viewModel.CurrentAddress = address),
            isLoading => Dispatcher.Dispatch(() => _viewModel.IsResourceLoading = isLoading)));

        platformView.SetWebChromeClient(new S3WebChromeClient(progress =>
            Dispatcher.Dispatch(() =>
            {
                _viewModel.LoadProgress = progress / 100.0;
                _viewModel.IsLoading = progress is > 0 and < 100;
            })));

        platformView.LoadUrl(_viewModel.HomeUrl);
        _platformReady = true;
#endif
    }

#if ANDROID
    private void OnPlatformWebViewLongClick(object? sender, AndroidViews.View.LongClickEventArgs e)
    {
        if (_platformWebView is null)
        {
            e.Handled = false;
            return;
        }

        var hit = _platformWebView.GetHitTestResult();
        if (hit.Type == AndroidWebkit.HitTestResult.ImageType)
        {
            var imageUrl = hit.Extra;
            if (!string.IsNullOrWhiteSpace(imageUrl))
            {
                e.Handled = true;
                Dispatcher.Dispatch(() => _ = ShowImageContextMenuAsync(imageUrl, null));
                return;
            }
        }
        else if (hit.Type == AndroidWebkit.HitTestResult.SrcImageAnchorType)
        {
            e.Handled = true;
            var fallbackSrc = hit.Extra;
            var looper = AndroidOS.Looper.MainLooper;
            if (looper != null)
            {
                var callback = new FocusNodeCallback(data =>
                {
                    var imageUrl = data?.GetString("src");
                    if (string.IsNullOrWhiteSpace(imageUrl))
                        imageUrl = fallbackSrc;
                    var linkUrl = data?.GetString("url");

                    if (!string.IsNullOrWhiteSpace(imageUrl))
                    {
                        Dispatcher.Dispatch(() => _ = ShowImageContextMenuAsync(imageUrl, linkUrl));
                    }
                });
                var handler = new AndroidOS.Handler(looper, callback);
                var msg = AndroidOS.Message.Obtain(handler);
                _platformWebView.RequestFocusNodeHref(msg);
                return;
            }

            if (!string.IsNullOrWhiteSpace(fallbackSrc))
            {
                Dispatcher.Dispatch(() => _ = ShowImageContextMenuAsync(fallbackSrc, null));
                return;
            }
        }

        e.Handled = false;
    }

    private sealed class FocusNodeCallback : Java.Lang.Object, AndroidOS.Handler.ICallback
    {
        private readonly Action<AndroidOS.Bundle?> _onHandled;

        public FocusNodeCallback(Action<AndroidOS.Bundle?> onHandled)
        {
            _onHandled = onHandled;
        }

        public bool HandleMessage(AndroidOS.Message msg)
        {
            _onHandled(msg.Data);
            return true;
        }
    }

    private async Task ShowImageContextMenuAsync(string imageUrl, string? linkUrl)
    {
        try
        {
            var fileName = ExtractFileName(imageUrl);
            var hasDistinctLink = !string.IsNullOrWhiteSpace(linkUrl) &&
                                  !string.Equals(linkUrl, imageUrl, StringComparison.OrdinalIgnoreCase);

            var options = new List<string>
            {
                "Open Image",
                "Save Image",
                "Share Image",
                "Copy Image URL"
            };

            if (hasDistinctLink)
            {
                options.Insert(1, "Open Link");
                options.Add("Copy Link URL");
            }

            var choice = await Shell.Current.DisplayActionSheetAsync(
                fileName,
                "Cancel",
                null,
                options.ToArray());

            switch (choice)
            {
                case "Open Image":
                    OpenInWebViewOrBrowser(imageUrl);
                    break;
                case "Open Link":
                    if (!string.IsNullOrWhiteSpace(linkUrl))
                        OpenInWebViewOrBrowser(linkUrl);
                    break;
                case "Save Image":
                    await SaveImageAsync(imageUrl, fileName);
                    break;
                case "Share Image":
                    await ShareImageAsync(imageUrl, fileName);
                    break;
                case "Copy Image URL":
                    await Clipboard.Default.SetTextAsync(ToDisplayUrl(imageUrl));
                    await Shell.Current.DisplayAlertAsync("Copied", "Image URL copied to clipboard.", "OK");
                    break;
                case "Copy Link URL":
                    if (!string.IsNullOrWhiteSpace(linkUrl))
                    {
                        await Clipboard.Default.SetTextAsync(ToDisplayUrl(linkUrl));
                        await Shell.Current.DisplayAlertAsync("Copied", "Link URL copied to clipboard.", "OK");
                    }
                    break;
            }
        }
        catch (Exception ex)
        {
            await Shell.Current.DisplayAlertAsync("Error", ex.Message, "OK");
        }
    }

    private void OpenInWebViewOrBrowser(string url)
    {
        var decision = ViewerNavigation.Decide(url, _viewModel.SiteDomain, _viewModel.VirtualHostName);
        switch (decision.Kind)
        {
            case ViewerNavigationKind.Allow:
            case ViewerNavigationKind.Rewrite:
                if (!string.IsNullOrEmpty(decision.Url))
                    NavigateTo(decision.Url);
                break;
            case ViewerNavigationKind.External:
                if (!string.IsNullOrEmpty(decision.Url))
                    _ = Launcher.Default.OpenAsync(decision.Url);
                break;
        }
    }

    private string ToDisplayUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(_viewModel.SiteDomain) ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return url;
        }

        if (string.Equals(uri.Host, _viewModel.VirtualHostName, StringComparison.OrdinalIgnoreCase))
        {
            var builder = new UriBuilder(uri)
            {
                Scheme = "https",
                Host = _viewModel.SiteDomain,
                Port = -1
            };
            return builder.Uri.ToString();
        }

        return url;
    }

    private async Task<(byte[] Bytes, string ContentType)?> FetchImageBytesAsync(string imageUrl)
    {
        if (imageUrl.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            var commaIndex = imageUrl.IndexOf(',');
            if (commaIndex <= 5) return null;
            var header = imageUrl[5..commaIndex];
            var dataPart = imageUrl[(commaIndex + 1)..];
            var mime = header.Split(';')[0];
            if (string.IsNullOrWhiteSpace(mime)) mime = "image/png";
            var bytes = header.Contains(";base64", StringComparison.OrdinalIgnoreCase)
                ? Convert.FromBase64String(dataPart)
                : System.Text.Encoding.UTF8.GetBytes(Uri.UnescapeDataString(dataPart));
            return (bytes, mime);
        }

        if (!Uri.TryCreate(imageUrl, UriKind.Absolute, out var uri)) return null;

        if (string.Equals(uri.Host, _viewModel.VirtualHostName, StringComparison.OrdinalIgnoreCase) &&
            _viewModel.ContentService is not null)
        {
            var path = Uri.UnescapeDataString(uri.AbsolutePath);
            var s3Content = await _viewModel.ContentService.GetContentAsync(path);
            if (s3Content is null) return null;
            return (s3Content.Value.Bytes, s3Content.Value.ContentType);
        }

        if (uri.Scheme is "http" or "https")
        {
            using var response = await SharedHttpClient.GetAsync(uri);
            response.EnsureSuccessStatusCode();
            var bytes = await response.Content.ReadAsByteArrayAsync();
            var contentType = response.Content.Headers.ContentType?.MediaType
                              ?? S3ContentService.ResolveContentType(uri.AbsolutePath);
            return (bytes, contentType);
        }

        return null;
    }

    private async Task SaveImageAsync(string imageUrl, string fileName)
    {
        var image = await FetchImageBytesAsync(imageUrl);
        if (image is null || image.Value.Bytes.Length == 0)
        {
            await Shell.Current.DisplayAlertAsync("Save Failed", "Could not download the image.", "OK");
            return;
        }

        var (bytes, contentType) = image.Value;
        fileName = EnsureImageExtension(fileName, contentType);

        var savedLocation = await SaveBytesToMediaStoreOrPicturesAsync(bytes, fileName, contentType);
        await Shell.Current.DisplayAlertAsync("Image Saved", $"Saved {fileName} to {savedLocation}.", "OK");
    }

    private async Task ShareImageAsync(string imageUrl, string fileName)
    {
        var image = await FetchImageBytesAsync(imageUrl);
        if (image is null || image.Value.Bytes.Length == 0)
        {
            await Shell.Current.DisplayAlertAsync("Share Failed", "Could not load the image.", "OK");
            return;
        }

        var (bytes, contentType) = image.Value;
        fileName = EnsureImageExtension(fileName, contentType);
        var tempPath = Path.Combine(FileSystem.CacheDirectory, fileName);
        await File.WriteAllBytesAsync(tempPath, bytes);

        await Share.Default.RequestAsync(new ShareFileRequest
        {
            Title = fileName,
            File = new ShareFile(tempPath, contentType)
        });
    }

    private static async Task<string> SaveBytesToMediaStoreOrPicturesAsync(byte[] bytes, string fileName, string contentType)
    {
        var context = global::Android.App.Application.Context;

        if (OperatingSystem.IsAndroidVersionAtLeast(29) && context.ContentResolver is { } resolver)
        {
            var isSvg = string.Equals(contentType, "image/svg+xml", StringComparison.OrdinalIgnoreCase);
            var collectionUri = isSvg
                ? AndroidProvider.MediaStore.Downloads.ExternalContentUri
                : AndroidProvider.MediaStore.Images.Media.ExternalContentUri;

            if (collectionUri != null)
            {
                var relativeDir = isSvg
                    ? Path.Combine(AndroidOS.Environment.DirectoryDownloads ?? "Download", "PointlessWaymarks")
                    : Path.Combine(AndroidOS.Environment.DirectoryPictures ?? "Pictures", "PointlessWaymarks");

                var values = new AndroidContent.ContentValues();
                values.Put(AndroidProvider.MediaStore.IMediaColumns.DisplayName, fileName);
                values.Put(AndroidProvider.MediaStore.IMediaColumns.MimeType, contentType);
                values.Put(AndroidProvider.MediaStore.IMediaColumns.RelativePath, relativeDir);
                values.Put(AndroidProvider.MediaStore.IMediaColumns.IsPending, 1);

                var itemUri = resolver.Insert(collectionUri, values);
                if (itemUri != null)
                {
                    await using (var outStream = resolver.OpenOutputStream(itemUri))
                    {
                        if (outStream != null)
                            await outStream.WriteAsync(bytes);
                    }

                    var updateValues = new AndroidContent.ContentValues();
                    updateValues.Put(AndroidProvider.MediaStore.IMediaColumns.IsPending, 0);
                    resolver.Update(itemUri, updateValues, null, null);
                    return isSvg ? "Downloads/PointlessWaymarks" : "Pictures/PointlessWaymarks";
                }
            }
        }

#pragma warning disable CS0618
        var picturesRoot = AndroidOS.Environment.GetExternalStoragePublicDirectory(AndroidOS.Environment.DirectoryPictures)?.AbsolutePath;
#pragma warning restore CS0618
        var targetDir = !string.IsNullOrWhiteSpace(picturesRoot)
            ? Path.Combine(picturesRoot, "PointlessWaymarks")
            : FileSystem.AppDataDirectory;
        Directory.CreateDirectory(targetDir);
        var fullPath = Path.Combine(targetDir, fileName);
        await File.WriteAllBytesAsync(fullPath, bytes);
        return targetDir;
    }

    private static string ExtractFileName(string imageUrl)
    {
        if (Uri.TryCreate(imageUrl, UriKind.Absolute, out var uri) && uri.Scheme != "data")
        {
            var name = Path.GetFileName(Uri.UnescapeDataString(uri.AbsolutePath));
            if (!string.IsNullOrWhiteSpace(name))
                return name;
        }

        return "image";
    }

    private static string EnsureImageExtension(string fileName, string contentType)
    {
        if (Path.HasExtension(fileName)) return fileName;

        var ext = contentType.ToLowerInvariant() switch
        {
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            "image/webp" => ".webp",
            "image/gif" => ".gif",
            "image/svg+xml" => ".svg",
            _ => ".jpg"
        };
        return fileName + ext;
    }
#endif

    public void GoBack()
    {
#if ANDROID
        if (_platformWebView is { } view && view.CanGoBack()) view.GoBack();
#endif
    }

    public void GoForward()
    {
#if ANDROID
        if (_platformWebView is { } view && view.CanGoForward()) view.GoForward();
#endif
    }

    public void Reload()
    {
#if ANDROID
        _platformWebView?.Reload();
#endif
    }

    public void GoHome()
    {
#if ANDROID
        _platformWebView?.LoadUrl(_viewModel.HomeUrl);
#endif
    }

    public void NavigateTo(string url)
    {
#if ANDROID
        _platformWebView?.LoadUrl(url);
#endif
    }
}