namespace PointlessWaymarks.SiteViewerMaui.Services;

public enum ViewerNavigationKind
{
    /// <summary>Allow the navigation to proceed inside the WebView.</summary>
    Allow,

    /// <summary>Cancel the navigation and load the rewritten (in-site) URL instead.</summary>
    Rewrite,

    /// <summary>Cancel the navigation and open the URL in the system browser.</summary>
    External,

    /// <summary>Cancel the navigation and do nothing (blank/unsupported URL).</summary>
    Block
}

public readonly record struct ViewerNavigationDecision(ViewerNavigationKind Kind, string? Url);

public sealed record ViewerNavigationItem(string Name, string Path);

/// <summary>
///     Pure (MAUI-free) reproduction of the desktop <c>SitePreviewControl</c> navigation rules:
///     block blank/non-http URLs; rewrite links that point at the live site domain so they stay on
///     the in-app virtual host; send everything that is not on the virtual host to the system
///     browser; otherwise allow the navigation.
/// </summary>
public static class ViewerNavigation
{
    public static IReadOnlyList<ViewerNavigationItem> NavigationItems { get; } =
    [
        new("Search", "/AllContentList.html"),
        new("Content Gallery", "/LatestContent.html"),
        new("Camera Roll", "/Photos/Galleries/CameraRoll.html"),
        new("Tags", "/Tags/AllTagsList.html"),
        new("File Search", "/Files/FileList.html"),
        new("GeoJson Search", "/GeoJson/GeoJsonList.html"),
        new("Line Search", "/Lines/LineList.html"),
        new("Link Search", "/Links/LinkList.html"),
        new("Note Search", "/Notes/NoteList.html"),
        new("Photo Search", "/Photos/PhotoList.html"),
        new("Point Search", "/Points/PointsList.html"),
        new("Post Search", "/Posts/PostList.html"),
        new("Trail Search", "/Trails/TrailList.html"),
        new("Video Search", "/Videos/VideoList.html")
    ];

    public static string? NormalizeAddressInput(string? input, string siteDomain, string virtualHost)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;

        var address = input.Trim();
        var protocolSeparator = address.IndexOf("://", StringComparison.Ordinal);
        var hasProtocol = protocolSeparator >= 0;
        var protocolRelative = address.StartsWith("//", StringComparison.Ordinal);

        if (hasProtocol)
            address = address[(protocolSeparator + 3)..];
        else if (protocolRelative)
            address = address[2..];

        if (hasProtocol || protocolRelative)
            address = StripAuthority(address);
        else
        {
            var separator = address.IndexOfAny(['/', '?', '#']);
            var firstSegment = separator < 0 ? address : address[..separator];
            var knownHost = string.Equals(firstSegment, siteDomain, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(firstSegment, $"www.{siteDomain}", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(firstSegment, virtualHost, StringComparison.OrdinalIgnoreCase);
            var portSeparator = firstSegment.LastIndexOf(':');
            var hasPort = portSeparator >= 0 &&
                          int.TryParse(firstSegment[(portSeparator + 1)..], out _);
            var dottedHostWithPath = separator > 0 &&
                                     address[separator] == '/' &&
                                     firstSegment.Contains('.', StringComparison.Ordinal);

            if (knownHost || hasPort || dottedHostWithPath)
                address = StripAuthority(address);
        }

        if (string.IsNullOrEmpty(address)) return "/";
        if (address[0] == '?' || address[0] == '#') return $"/{address}";
        return address[0] == '/' ? address : $"/{address}";
    }

    private static string StripAuthority(string address)
    {
        var separator = address.IndexOfAny(['/', '?', '#']);
        if (separator < 0) return string.Empty;
        return address[separator..];
    }

    public static ViewerNavigationDecision Decide(string? uri, string siteDomain, string virtualHost)
    {
        if (string.IsNullOrEmpty(uri))
            return new ViewerNavigationDecision(ViewerNavigationKind.Block, null);

        if (!uri.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            return new ViewerNavigationDecision(ViewerNavigationKind.Block, null);

        // The content service rewrites html/css/js so that in-site links point at the virtual host,
        // but this also catches links produced by JavaScript at runtime that still point at the site.
        if (!string.IsNullOrEmpty(siteDomain) &&
            uri.Contains(siteDomain, StringComparison.CurrentCultureIgnoreCase) &&
            !uri.Contains(virtualHost, StringComparison.CurrentCultureIgnoreCase))
        {
            var rewritten = uri.Replace($"//{siteDomain}", $"//{virtualHost}", StringComparison.OrdinalIgnoreCase);
            return new ViewerNavigationDecision(ViewerNavigationKind.Rewrite, rewritten);
        }

        Uri parsed;
        try
        {
            parsed = new Uri(uri);
        }
        catch
        {
            return new ViewerNavigationDecision(ViewerNavigationKind.Block, null);
        }

        if (!string.Equals(parsed.Authority, virtualHost, StringComparison.CurrentCultureIgnoreCase))
            return new ViewerNavigationDecision(ViewerNavigationKind.External, uri);

        return new ViewerNavigationDecision(ViewerNavigationKind.Allow, uri);
    }
}