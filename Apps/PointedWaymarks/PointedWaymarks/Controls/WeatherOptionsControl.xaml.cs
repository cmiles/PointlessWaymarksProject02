using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PointedWaymarks.Services;

namespace PointedWaymarks.Controls;

public partial class WeatherOptionsControl : UserControl
{
    public event EventHandler<(string Type, bool IsVisible)>? WeatherOverlayToggled;
    public event EventHandler? AllWeatherOverlaysTurnedOff;
    public event EventHandler? CloseRequested;

    private bool _isTemp;
    private bool _isWind;
    private bool _isRadar;
    private bool _isPrecip;
    private bool _isCloud;
    private bool _isPressure;

    public WeatherOptionsControl()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            UpdateTheme();
            LoadState();
        };
    }

    public void LoadState()
    {
        _isTemp = AppSettingsService.LoadWeatherOverlayVisible("temperature");
        _isWind = AppSettingsService.LoadWeatherOverlayVisible("wind");
        _isRadar = AppSettingsService.LoadWeatherOverlayVisible("radar");
        _isPrecip = AppSettingsService.LoadWeatherOverlayVisible("precipitation");
        _isCloud = AppSettingsService.LoadWeatherOverlayVisible("clouds");
        _isPressure = AppSettingsService.LoadWeatherOverlayVisible("pressure");

        UpdateAllButtons();
    }

    private void UpdateAllButtons()
    {
        UpdateButtonState(BtnToggleTemp, "🌡️ Temperature", _isTemp);
        UpdateButtonState(BtnToggleWind, "💨 Wind", _isWind);
        UpdateButtonState(BtnToggleRadar, "📡 Radar", _isRadar);
        UpdateButtonState(BtnTogglePrecip, "🌧️ Rain & Snow", _isPrecip);
        UpdateButtonState(BtnToggleCloud, "☁️ Clouds", _isCloud);
        UpdateButtonState(BtnTogglePressure, "⏱️ Pressure", _isPressure);
    }

    private void UpdateButtonState(Button? btn, string label, bool isActive)
    {
        if (btn == null) return;
        var tm = ThemeManager.Current;

        btn.Content = $"{label}: {(isActive ? "ON" : "OFF")}";
        if (isActive)
        {
            btn.Background = tm.ButtonActiveBackground;
            btn.BorderBrush = tm.ButtonActiveBorder;
            btn.Foreground = tm.ButtonActiveForeground;
        }
        else
        {
            btn.Background = tm.ButtonInactiveBackground;
            btn.BorderBrush = tm.ButtonInactiveBorder;
            btn.Foreground = tm.TextPrimary;
        }
    }

    public void UpdateTheme()
    {
        var tm = ThemeManager.Current;

        if (CardBorder != null)
        {
            CardBorder.Background = tm.HeaderBackground;
            CardBorder.BorderBrush = tm.HeaderBorder;
        }

        if (Divider1 != null) Divider1.Background = tm.HeaderBorder;
        if (TxtDialogTitle != null) TxtDialogTitle.Foreground = tm.TextPrimary;
        if (TxtHelp != null) TxtHelp.Foreground = tm.TextSecondary;
        if (TxtFooterHint != null) TxtFooterHint.Foreground = tm.TextMuted;

        if (BtnCloseDialog != null)
        {
            BtnCloseDialog.Background = tm.ButtonInactiveBackground;
            BtnCloseDialog.BorderBrush = tm.ButtonInactiveBorder;
            BtnCloseDialog.Foreground = tm.TextPrimary;
        }

        if (BtnCloseBottom != null)
        {
            BtnCloseBottom.Background = tm.ButtonInactiveBackground;
            BtnCloseBottom.BorderBrush = tm.ButtonInactiveBorder;
            BtnCloseBottom.Foreground = tm.TextPrimary;
        }

        if (BtnTurnOffAll != null)
        {
            BtnTurnOffAll.Background = tm.ButtonInactiveBackground;
            BtnTurnOffAll.BorderBrush = tm.ButtonInactiveBorder;
            BtnTurnOffAll.Foreground = tm.TextSecondary;
        }

        UpdateAllButtons();
    }

    private void BtnToggleTemp_Click(object sender, RoutedEventArgs e)
    {
        _isTemp = !_isTemp;
        AppSettingsService.SaveWeatherOverlayVisible("temperature", _isTemp);
        UpdateButtonState(BtnToggleTemp, "🌡️ Temperature", _isTemp);
        WeatherOverlayToggled?.Invoke(this, ("temperature", _isTemp));
    }

    private void BtnToggleWind_Click(object sender, RoutedEventArgs e)
    {
        _isWind = !_isWind;
        AppSettingsService.SaveWeatherOverlayVisible("wind", _isWind);
        UpdateButtonState(BtnToggleWind, "💨 Wind", _isWind);
        WeatherOverlayToggled?.Invoke(this, ("wind", _isWind));
    }

    private void BtnToggleRadar_Click(object sender, RoutedEventArgs e)
    {
        _isRadar = !_isRadar;
        AppSettingsService.SaveWeatherOverlayVisible("radar", _isRadar);
        UpdateButtonState(BtnToggleRadar, "📡 Radar", _isRadar);
        WeatherOverlayToggled?.Invoke(this, ("radar", _isRadar));
    }

    private void BtnTogglePrecip_Click(object sender, RoutedEventArgs e)
    {
        _isPrecip = !_isPrecip;
        AppSettingsService.SaveWeatherOverlayVisible("precipitation", _isPrecip);
        UpdateButtonState(BtnTogglePrecip, "🌧️ Rain & Snow", _isPrecip);
        WeatherOverlayToggled?.Invoke(this, ("precipitation", _isPrecip));
    }

    private void BtnToggleCloud_Click(object sender, RoutedEventArgs e)
    {
        _isCloud = !_isCloud;
        AppSettingsService.SaveWeatherOverlayVisible("clouds", _isCloud);
        UpdateButtonState(BtnToggleCloud, "☁️ Clouds", _isCloud);
        WeatherOverlayToggled?.Invoke(this, ("clouds", _isCloud));
    }

    private void BtnTogglePressure_Click(object sender, RoutedEventArgs e)
    {
        _isPressure = !_isPressure;
        AppSettingsService.SaveWeatherOverlayVisible("pressure", _isPressure);
        UpdateButtonState(BtnTogglePressure, "⏱️ Pressure", _isPressure);
        WeatherOverlayToggled?.Invoke(this, ("pressure", _isPressure));
    }

    private void BtnTurnOffAll_Click(object sender, RoutedEventArgs e)
    {
        _isTemp = false;
        _isWind = false;
        _isRadar = false;
        _isPrecip = false;
        _isCloud = false;
        _isPressure = false;

        AppSettingsService.SaveWeatherOverlayVisible("temperature", false);
        AppSettingsService.SaveWeatherOverlayVisible("wind", false);
        AppSettingsService.SaveWeatherOverlayVisible("radar", false);
        AppSettingsService.SaveWeatherOverlayVisible("precipitation", false);
        AppSettingsService.SaveWeatherOverlayVisible("clouds", false);
        AppSettingsService.SaveWeatherOverlayVisible("pressure", false);

        UpdateAllButtons();
        AllWeatherOverlaysTurnedOff?.Invoke(this, EventArgs.Empty);
    }

    private void BtnClose_Click(object? sender, RoutedEventArgs e)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}
