using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PointedHorizons.Services;

namespace PointedHorizons.Controls;

public partial class AboutControl
{
    public AboutControl()
    {
        InitializeComponent();
        Loaded += (_, _) => UpdateTheme();
        ThemeManager.Current.ThemeChanged += (_, _) => Dispatcher.BeginInvoke(() => UpdateTheme());
    }

    private void Hyperlink_Click(object sender, RoutedEventArgs _)
    {
        if (sender is not HyperlinkButton { NavigateUri: not null } btn) return;
        try
        {
            OpenSilver.Interop.ExecuteJavaScriptVoid($"window.open('{btn.NavigateUri.AbsoluteUri}', '_blank');");
        }
        catch
        {
            // OpenSilver default navigation
        }
    }

    public void UpdateTheme(bool _ = false)
    {
        var tm = ThemeManager.Current;

        if (MainBorder != null)
        {
            MainBorder.Background = new SolidColorBrush(Colors.Transparent);
            MainBorder.BorderBrush = null;
            MainBorder.BorderThickness = new Thickness(0);
        }

        if (HeaderBorder != null)
        {
            HeaderBorder.Background = tm.ButtonInactiveBackground;
            HeaderBorder.BorderBrush = tm.ButtonInactiveBorder;
        }

        if (TxtAboutTitle != null) TxtAboutTitle.Foreground = tm.TextPrimary;

        Border?[] cards =
        [
            CardTopInfo,
            CardPackageOpenSilver,
            CardPackageMapLibre,
            CardPackagePmTiles,
            CardPackageDem,
            CardLayerOsm,
            CardLayerOpenTopo,
            CardLayerEsri,
            CardLayerUsgs,
            CardLayerPadUs,
            CardAppLicense
        ];
        foreach (var c in cards)
        {
            if (c == null) continue;
            c.Background = tm.ButtonInactiveBackground;
            c.BorderBrush = tm.ButtonInactiveBorder;
        }

        TextBlock?[] headings =
        [
            TxtHeadingPackages,
            TxtHeadingMapLayers,
            TxtPkg1Title,
            TxtPkg2Title,
            TxtPkgPmTilesTitle,
            TxtPkg3Title,
            TxtLayerOsmTitle,
            TxtLayerOpenTopoTitle,
            TxtLayerEsriTitle,
            TxtLayerUsgsTitle,
            TxtLayerPadUsTitle,
            TxtAppLicenseTitle,
            TxtBioLicenseValue
        ];
        foreach (var h in headings)
        {
            if (h == null) continue;
            h.Foreground = tm.TextPrimary;
        }

        TextBlock?[] bodies =
        [
            TxtBioText1,
            TxtBioText2,
            TxtBioWebsiteLabel,
            TxtBioPhotoLabel,
            TxtBioSourceLabel,
            TxtBioLinkedInLabel,
            TxtBioLicenseLabel,
            TxtPkg1Desc,
            TxtPkg2Desc,
            TxtPkgPmTilesDesc,
            TxtPkg3Desc,
            TxtLayerOsmDesc,
            TxtLayerOpenTopoDesc,
            TxtLayerEsriDesc,
            TxtLayerUsgsDesc,
            TxtLayerPadUsDesc,
            TxtAppLicenseDesc
        ];
        foreach (var b in bodies)
        {
            if (b == null) continue;
            b.Foreground = tm.TextSecondary;
        }
    }
}