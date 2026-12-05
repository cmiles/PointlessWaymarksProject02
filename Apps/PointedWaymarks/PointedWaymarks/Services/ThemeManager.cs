#nullable enable
using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using OpenSilver.Themes.Modern;
using PointedWaymarks.Themes;

namespace PointedWaymarks.Services
{
    public enum AppThemeMode
    {
        System,
        Dark,
        Light
    }

    public sealed class ThemeManager : INotifyPropertyChanged
    {
        private static readonly ThemeManager _instance = new();
        public static ThemeManager Current => _instance;

        private AppThemeMode _mode = AppThemeMode.Dark;
        private bool _isSystemDark = true;
        private bool _isInitialized;

        public event PropertyChangedEventHandler? PropertyChanged;
        public event EventHandler? ThemeChanged;

        private ThemeManager() { }

        public void Initialize()
        {
            if (_isInitialized) return;

            try
            {
                object? savedObj = OpenSilver.Interop.ExecuteJavaScript(
                    "localStorage.getItem('pointedwaymarks_theme_mode') || 'Dark'");
                var saved = savedObj?.ToString() ?? "Dark";
                if (Enum.TryParse<AppThemeMode>(saved, out var savedMode))
                {
                    _mode = savedMode;
                }

                _isSystemDark = QuerySystemDarkTheme();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("ThemeManager Init error: " + ex.Message);
                _isSystemDark = true;
            }

            _isInitialized = true;
            ApplyTheme();
        }

        public static bool QuerySystemDarkTheme()
        {
            try
            {
                object? darkObj = OpenSilver.Interop.ExecuteJavaScript(
                    "Boolean(window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches)");

                if (darkObj is bool b) return b;
                if (bool.TryParse(darkObj?.ToString(), out var parsedDark)) return parsedDark;
            }
            catch { }
            return true;
        }

        public AppThemeMode Mode
        {
            get => _mode;
            set
            {
                if (_mode != value)
                {
                    _mode = value;
                    try
                    {
                        OpenSilver.Interop.ExecuteJavaScriptVoid(
                            $"localStorage.setItem('pointedwaymarks_theme_mode', '{_mode}')");
                    }
                    catch { }

                    ApplyTheme();
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Mode)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDark)));
                }
            }
        }

        public bool IsDark
        {
            get
            {
                return _mode switch
                {
                    AppThemeMode.Light => false,
                    AppThemeMode.Dark => true,
                    _ => _isSystemDark
                };
            }
        }

        public void ToggleTheme()
        {
            Mode = IsDark ? AppThemeMode.Light : AppThemeMode.Dark;
        }

        public void ApplyTheme()
        {
            var app = Application.Current;
            if (app != null)
            {
                var newDict = IsDark ? (ResourceDictionary)new DarkTheme() : new LightTheme();

                // Mutate existing SolidColorBrush instances in app.Resources so StaticResource bindings update instantly
                foreach (var key in newDict.Keys)
                {
                    if (app.Resources.Contains(key))
                    {
                        if (app.Resources[key] is SolidColorBrush existingBrush && newDict[key] is SolidColorBrush newBrush)
                        {
                            existingBrush.Color = newBrush.Color;
                        }
                        else
                        {
                            app.Resources[key] = newDict[key];
                        }
                    }
                    else
                    {
                        app.Resources.Add(key, newDict[key]);
                    }
                }

                // Also update ModernTheme palette if available
                if (app.Theme is ModernTheme mt)
                {
                    mt.CurrentPalette = IsDark ? ModernTheme.Palettes.Dark : ModernTheme.Palettes.Light;
                }
            }

            try
            {
                var bg = IsDark ? "#070A10" : "#F1F5F9";
                OpenSilver.Interop.ExecuteJavaScriptVoid(
                    $"(function() {{ document.body.style.backgroundColor = '{bg}'; var r = document.getElementById('opensilver-root'); if (r) r.style.backgroundColor = '{bg}'; }})();");
            }
            catch { }

            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDark)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PageBackground)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HeaderBackground)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HeaderBorder)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CardBackground)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CardBorder)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MapOverlayBackground)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MapOverlayBorder)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TextPrimary)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TextSecondary)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Accent)));
            ThemeChanged?.Invoke(this, EventArgs.Empty);
        }

        // Semantic dynamic brushes
        public SolidColorBrush PageBackground => IsDark ? BrushDarkPageBg : BrushLightPageBg;
        public SolidColorBrush HeaderBackground => IsDark ? BrushDarkHeaderBg : BrushLightHeaderBg;
        public SolidColorBrush HeaderBorder => IsDark ? BrushDarkHeaderBorder : BrushLightHeaderBorder;
        public SolidColorBrush CardBackground => IsDark ? BrushDarkCardBg : BrushLightCardBg;
        public SolidColorBrush CardBorder => IsDark ? BrushDarkCardBorder : BrushLightCardBorder;
        public SolidColorBrush MapOverlayBackground => IsDark ? BrushDarkMapOverlayBg : BrushLightMapOverlayBg;
        public SolidColorBrush MapOverlayBorder => IsDark ? BrushDarkMapOverlayBorder : BrushLightMapOverlayBorder;
        public SolidColorBrush SplitBarBackground => IsDark ? BrushDarkSplitBarBg : BrushLightSplitBarBg;
        public SolidColorBrush SplitBarBorder => IsDark ? BrushDarkSplitBarBorder : BrushLightSplitBarBorder;

        public SolidColorBrush TextPrimary => IsDark ? BrushDarkTextPrimary : BrushLightTextPrimary;
        public SolidColorBrush TextSecondary => IsDark ? BrushDarkTextSecondary : BrushLightTextSecondary;
        public SolidColorBrush TextMuted => IsDark ? BrushDarkTextMuted : BrushLightTextMuted;
        public SolidColorBrush Accent => IsDark ? BrushSkyAccentDark : BrushSkyAccentLight;

        public SolidColorBrush ButtonActiveBackground => BrushSkyActive;
        public SolidColorBrush ButtonActiveBorder => BrushSkyActive;
        public SolidColorBrush ButtonActiveForeground => BrushWhite;

        public SolidColorBrush ButtonInactiveBackground => IsDark ? BrushDarkButtonBg : BrushLightButtonBg;
        public SolidColorBrush ButtonInactiveBorder => IsDark ? BrushDarkButtonBorder : BrushLightButtonBorder;
        public SolidColorBrush ButtonInactiveForeground => IsDark ? BrushDarkButtonFg : BrushLightButtonFg;

        public SolidColorBrush InputBoxBackground => IsDark ? BrushDarkInputBg : BrushLightInputBg;
        public SolidColorBrush InputBoxBorder => IsDark ? BrushDarkInputBorder : BrushLightInputBorder;

        public static readonly SolidColorBrush BrushLightPageBg = new(Color.FromArgb(255, 241, 245, 249));
        public static readonly SolidColorBrush BrushDarkPageBg = new(Color.FromArgb(255, 7, 10, 16));

        public static readonly SolidColorBrush BrushLightHeaderBg = new(Color.FromArgb(255, 255, 255, 255));
        public static readonly SolidColorBrush BrushDarkHeaderBg = new(Color.FromArgb(255, 11, 15, 25));

        public static readonly SolidColorBrush BrushLightHeaderBorder = new(Color.FromArgb(255, 226, 232, 240));
        public static readonly SolidColorBrush BrushDarkHeaderBorder = new(Color.FromArgb(255, 30, 41, 59));

        public static readonly SolidColorBrush BrushLightCardBg = new(Color.FromArgb(255, 255, 255, 255));
        public static readonly SolidColorBrush BrushDarkCardBg = new(Color.FromArgb(255, 30, 41, 59));
        public static readonly SolidColorBrush BrushLightCardBorder = new(Color.FromArgb(255, 203, 213, 225));
        public static readonly SolidColorBrush BrushDarkCardBorder = new(Color.FromArgb(255, 51, 65, 85));

        public static readonly SolidColorBrush BrushLightMapOverlayBg = new(Color.FromArgb(240, 255, 255, 255));
        public static readonly SolidColorBrush BrushDarkMapOverlayBg = new(Color.FromArgb(230, 15, 23, 42));

        public static readonly SolidColorBrush BrushLightMapOverlayBorder = new(Color.FromArgb(255, 203, 213, 225));
        public static readonly SolidColorBrush BrushDarkMapOverlayBorder = new(Color.FromArgb(255, 51, 65, 85));

        public static readonly SolidColorBrush BrushLightSplitBarBg = new(Color.FromArgb(255, 248, 250, 252));
        public static readonly SolidColorBrush BrushDarkSplitBarBg = new(Color.FromArgb(255, 10, 14, 23));

        public static readonly SolidColorBrush BrushLightSplitBarBorder = new(Color.FromArgb(255, 226, 232, 240));
        public static readonly SolidColorBrush BrushDarkSplitBarBorder = new(Color.FromArgb(255, 30, 41, 59));

        public static readonly SolidColorBrush BrushLightTextPrimary = new(Color.FromArgb(255, 15, 23, 42));
        public static readonly SolidColorBrush BrushDarkTextPrimary = new(Color.FromArgb(255, 248, 250, 252));

        public static readonly SolidColorBrush BrushLightTextSecondary = new(Color.FromArgb(255, 100, 116, 139));
        public static readonly SolidColorBrush BrushDarkTextSecondary = new(Color.FromArgb(255, 148, 163, 184));

        public static readonly SolidColorBrush BrushLightTextMuted = new(Color.FromArgb(255, 148, 163, 184));
        public static readonly SolidColorBrush BrushDarkTextMuted = new(Color.FromArgb(255, 100, 116, 139));

        public static readonly SolidColorBrush BrushSkyAccentDark = new(Color.FromArgb(255, 56, 189, 248));
        public static readonly SolidColorBrush BrushSkyAccentLight = new(Color.FromArgb(255, 2, 132, 199));
        public static readonly SolidColorBrush BrushSkyActive = new(Color.FromArgb(255, 2, 132, 199));
        public static readonly SolidColorBrush BrushWhite = new(Colors.White);

        public static readonly SolidColorBrush BrushLightButtonBg = new(Color.FromArgb(255, 241, 245, 249));
        public static readonly SolidColorBrush BrushDarkButtonBg = new(Color.FromArgb(255, 30, 41, 59));

        public static readonly SolidColorBrush BrushLightButtonBorder = new(Color.FromArgb(255, 203, 213, 225));
        public static readonly SolidColorBrush BrushDarkButtonBorder = new(Color.FromArgb(255, 51, 65, 85));

        public static readonly SolidColorBrush BrushLightButtonFg = new(Color.FromArgb(255, 15, 23, 42));
        public static readonly SolidColorBrush BrushDarkButtonFg = new(Color.FromArgb(255, 248, 250, 252));

        public static readonly SolidColorBrush BrushLightInputBg = new(Color.FromArgb(255, 255, 255, 255));
        public static readonly SolidColorBrush BrushDarkInputBg = new(Color.FromArgb(255, 11, 15, 25));
        public static readonly SolidColorBrush BrushLightInputBorder = new(Color.FromArgb(255, 148, 163, 184));
        public static readonly SolidColorBrush BrushDarkInputBorder = new(Color.FromArgb(255, 71, 85, 105));
    }
}
