#nullable enable
using System;
using System.Windows;
using System.Windows.Controls;
using PwTrackTrimmer.Services;

namespace PwTrackTrimmer.Controls
{
    public partial class AboutWindowControl : UserControl
    {
        public AboutWindowControl()
        {
            this.InitializeComponent();
            Loaded += (_, _) => UpdateTheme();
            ThemeManager.Current.ThemeChanged += (_, _) => Dispatcher.BeginInvoke(() => UpdateTheme());
        }

        public void UpdateTheme()
        {
            var tm = ThemeManager.Current;

            if (WindowBorder != null)
            {
                WindowBorder.Background = tm.CardBackground;
                WindowBorder.BorderBrush = tm.IsDark ? ThemeManager.BrushSkyAccent : ThemeManager.BrushSkyAccentDark;
            }

            if (HeaderBorder != null)
            {
                HeaderBorder.Background = tm.SubCardBackground;
                HeaderBorder.BorderBrush = tm.Divider;
            }

            if (TxtTitle != null) TxtTitle.Foreground = tm.TextPrimary;

            if (BtnCloseHeader != null)
            {
                BtnCloseHeader.Background = tm.ControlBackground;
                BtnCloseHeader.BorderBrush = tm.ControlBorder;
                BtnCloseHeader.Foreground = tm.ControlForeground;
            }

            if (ContentScrollViewer != null)
            {
                ContentScrollViewer.Background = tm.PageBackground;
            }

            if (CardTopInfo != null)
            {
                CardTopInfo.Background = tm.SubCardBackground;
                CardTopInfo.BorderBrush = tm.SubCardBorder;
            }

            if (TxtBioTitle != null) TxtBioTitle.Foreground = tm.TextPrimary;
            if (TxtBioDesc1 != null) TxtBioDesc1.Foreground = tm.TextSecondary;
            if (TxtBioDesc2 != null) TxtBioDesc2.Foreground = tm.TextSecondary;
            if (TxtWebsiteLabel != null) TxtWebsiteLabel.Foreground = tm.TextMuted;
            if (TxtPhotoLabel != null) TxtPhotoLabel.Foreground = tm.TextMuted;
            if (TxtLinkedInLabel != null) TxtLinkedInLabel.Foreground = tm.TextMuted;
            if (TxtLicenseLabel != null) TxtLicenseLabel.Foreground = tm.TextMuted;
            if (TxtLicenseValue != null) TxtLicenseValue.Foreground = tm.TextPrimary;

            if (TxtPackagesHeader != null) TxtPackagesHeader.Foreground = tm.TextMuted;

            Border?[] cards =
            [
                CardPkgOpenSilver,
                CardPkgGarmin,
                CardPkgNts,
                CardPkgLeaflet,
                CardPkgPhotino,
                CardPkgDem,
                CardAppLicense
            ];
            foreach (var c in cards)
            {
                if (c == null) continue;
                c.Background = tm.SubCardBackground;
                c.BorderBrush = tm.SubCardBorder;
            }

            TextBlock?[] pkgTitles =
            [
                TxtPkgOpenSilverTitle,
                TxtPkgGarminTitle,
                TxtPkgNtsTitle,
                TxtPkgLeafletTitle,
                TxtPkgPhotinoTitle,
                TxtPkgDemTitle,
                TxtAppLicenseTitle
            ];
            foreach (var t in pkgTitles)
            {
                if (t == null) continue;
                t.Foreground = tm.TextPrimary;
            }

            TextBlock?[] pkgDescs =
            [
                TxtPkgOpenSilverDesc,
                TxtPkgGarminDesc,
                TxtPkgNtsDesc,
                TxtPkgLeafletDesc,
                TxtPkgPhotinoDesc,
                TxtPkgDemDesc,
                TxtAppLicenseDesc
            ];
            foreach (var d in pkgDescs)
            {
                if (d == null) continue;
                d.Foreground = tm.TextSecondary;
            }

            if (FooterBorder != null)
            {
                FooterBorder.Background = tm.SubCardBackground;
                FooterBorder.BorderBrush = tm.Divider;
            }

            if (TxtFooterText != null) TxtFooterText.Foreground = tm.TextMuted;

            if (BtnCloseFooter != null)
            {
                BtnCloseFooter.Background = tm.ControlBackground;
                BtnCloseFooter.BorderBrush = tm.ControlBorder;
                BtnCloseFooter.Foreground = tm.ControlForeground;
            }
        }

        private void Hyperlink_Click(object sender, RoutedEventArgs e)
        {
            if (sender is HyperlinkButton btn && btn.NavigateUri != null)
            {
                try
                {
                    OpenSilver.Interop.ExecuteJavaScriptVoid($"window.open('{btn.NavigateUri.AbsoluteUri}', '_blank');");
                }
                catch
                {
                    // OpenSilver default handler
                }
            }
        }
    }
}
