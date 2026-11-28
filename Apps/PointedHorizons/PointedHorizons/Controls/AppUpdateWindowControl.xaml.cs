using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using OpenSilver;
using PointedHorizons.ViewModels;

namespace PointedHorizons.Controls;

public partial class AppUpdateWindowControl
{
    private MainViewModel? _subscribedVm;

    public AppUpdateWindowControl()
    {
        InitializeComponent();

        Loaded += AppUpdateWindowControl_Loaded;
        Unloaded += AppUpdateWindowControl_Unloaded;
        DataContextChanged += AppUpdateWindowControl_DataContextChanged;
        SizeChanged += AppUpdateWindowControl_SizeChanged;
    }

    private void AppUpdateWindowControl_Loaded(object sender, RoutedEventArgs e)
    {
        HookDataContext();
        ApplyResponsiveLayout(ActualWidth);
    }

    private void AppUpdateWindowControl_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width > 0)
        {
            ApplyResponsiveLayout(e.NewSize.Width);
        }
    }

    private void AppUpdateWindowControl_Unloaded(object sender, RoutedEventArgs e)
    {
        UnhookDataContext();
    }

    private void AppUpdateWindowControl_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        HookDataContext();
    }

    private void HookDataContext()
    {
        if (_subscribedVm != null)
        {
            _subscribedVm.PropertyChanged -= OnViewModelPropertyChanged;
            _subscribedVm = null;
        }

        if (DataContext is MainViewModel vm)
        {
            _subscribedVm = vm;
            _subscribedVm.PropertyChanged += OnViewModelPropertyChanged;
            UpdateProgressBar(vm.UpdateDownloadPercent);
            UpdateVersionDisplay(vm);
        }
    }

    private void UnhookDataContext()
    {
        if (_subscribedVm != null)
        {
            _subscribedVm.PropertyChanged -= OnViewModelPropertyChanged;
            _subscribedVm = null;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;

        switch (e.PropertyName)
        {
            case nameof(MainViewModel.UpdateDownloadPercent):
                Dispatcher.BeginInvoke(() => UpdateProgressBar(vm.UpdateDownloadPercent));
                break;
            case nameof(MainViewModel.UpdateCurrentVersion)
                or nameof(MainViewModel.UpdateNewVersion)
                or nameof(MainViewModel.ShowNewVersionComparison):
                Dispatcher.BeginInvoke(() => UpdateVersionDisplay(vm));
                break;
            case nameof(MainViewModel.UpdateInstallerFileName)
                or nameof(MainViewModel.UpdateWindowTitle):
                Dispatcher.BeginInvoke(ApplyWordBreakStyles);
                break;
        }
    }

    public void ApplyResponsiveLayout(double width)
    {
        if (width <= 0) width = ActualWidth;
        if (width <= 0) return;

        var isCompact = width < 460;

        if (PackageInfoGrid != null && InfoPackageLabelText != null && InfoPackageValueText != null)
        {
            if (isCompact)
            {
                // Small screen: stack label on row 0 and package value on row 1 spanning full width
                Grid.SetRow(InfoPackageValueText, 1);
                Grid.SetColumn(InfoPackageValueText, 0);
                Grid.SetColumnSpan(InfoPackageValueText, 2);
                InfoPackageLabelText.Margin = new Thickness(0, 0, 0, 2);
                InfoPackageValueText.Margin = new Thickness(0, 0, 0, 4);
            }
            else
            {
                // Desktop / wide screen: label in column 0, package value in column 1
                Grid.SetRow(InfoPackageValueText, 0);
                Grid.SetColumn(InfoPackageValueText, 1);
                Grid.SetColumnSpan(InfoPackageValueText, 1);
                InfoPackageLabelText.Margin = new Thickness(0, 4, 0, 0);
                InfoPackageValueText.Margin = new Thickness(0);
            }
        }

        if (ProgressInfoGrid != null && ProgressStatusText != null && ProgressPercentText != null)
        {
            if (isCompact)
            {
                // Small screen: stack status on row 0 and file size / percent on row 1
                Grid.SetRow(ProgressPercentText, 1);
                Grid.SetColumn(ProgressPercentText, 0);
                Grid.SetColumnSpan(ProgressPercentText, 2);
                ProgressPercentText.TextAlignment = TextAlignment.Left;
                ProgressPercentText.Margin = new Thickness(0, 4, 0, 0);
            }
            else
            {
                // Desktop: side by side
                Grid.SetRow(ProgressPercentText, 0);
                Grid.SetColumn(ProgressPercentText, 1);
                Grid.SetColumnSpan(ProgressPercentText, 1);
                ProgressPercentText.TextAlignment = TextAlignment.Right;
                ProgressPercentText.Margin = new Thickness(0);
            }
        }

        if (WindowRootBorder != null)
        {
            WindowRootBorder.Margin = isCompact ? new Thickness(8) : new Thickness(0);
        }

        if (BtnCloseHeader != null)
        {
            if (isCompact)
            {
                BtnCloseHeader.Width = 36;
                BtnCloseHeader.Height = 36;
                BtnCloseHeader.FontSize = 13;
            }
            else
            {
                BtnCloseHeader.Width = 26;
                BtnCloseHeader.Height = 26;
                BtnCloseHeader.FontSize = 11;
            }
        }

        if (FooterButtonsGrid != null && BtnDismiss != null && BtnUpdate != null)
        {
            if (isCompact)
            {
                // Small screen: stack buttons vertically and make them twice their current height (~52px) for touch friendliness
                Grid.SetRow(BtnDismiss, 1);
                Grid.SetColumn(BtnDismiss, 0);
                Grid.SetColumnSpan(BtnDismiss, 2);
                BtnDismiss.HorizontalAlignment = HorizontalAlignment.Stretch;
                BtnDismiss.Margin = new Thickness(0, 10, 0, 0);
                BtnDismiss.MinHeight = 52;
                BtnDismiss.Padding = new Thickness(14, 14, 14, 14);
                BtnDismiss.FontSize = 13.5;

                Grid.SetRow(BtnUpdate, 0);
                Grid.SetColumn(BtnUpdate, 0);
                Grid.SetColumnSpan(BtnUpdate, 2);
                BtnUpdate.HorizontalAlignment = HorizontalAlignment.Stretch;
                BtnUpdate.Margin = new Thickness(0);
                BtnUpdate.MinHeight = 52;
                BtnUpdate.Padding = new Thickness(14, 14, 14, 14);
                BtnUpdate.FontSize = 13.5;
            }
            else
            {
                // Desktop: side by side with standard desktop height (~26px)
                Grid.SetRow(BtnDismiss, 0);
                Grid.SetColumn(BtnDismiss, 0);
                Grid.SetColumnSpan(BtnDismiss, 1);
                BtnDismiss.HorizontalAlignment = HorizontalAlignment.Left;
                BtnDismiss.Margin = new Thickness(0);
                BtnDismiss.MinHeight = 26;
                BtnDismiss.Padding = new Thickness(12, 6, 12, 6);
                BtnDismiss.FontSize = 11;

                Grid.SetRow(BtnUpdate, 0);
                Grid.SetColumn(BtnUpdate, 1);
                Grid.SetColumnSpan(BtnUpdate, 1);
                BtnUpdate.HorizontalAlignment = HorizontalAlignment.Right;
                BtnUpdate.Margin = new Thickness(0);
                BtnUpdate.MinHeight = 26;
                BtnUpdate.Padding = new Thickness(14, 6, 14, 6);
                BtnUpdate.FontSize = 11;
            }
        }

        ApplyWordBreakStyles();
    }

    private void ApplyWordBreakStyles()
    {
        try
        {
            static void SetBreak(FrameworkElement? element)
            {
                if (element == null) return;
                var div = Interop.GetDiv(element);
                if (div != null)
                {
                    Interop.ExecuteJavaScriptVoid("""
                                                      var el = $0;
                                                      if (el) {
                                                          el.style.wordBreak = 'break-word';
                                                          el.style.overflowWrap = 'anywhere';
                                                          el.style.whiteSpace = 'normal';
                                                          el.style.maxWidth = '100%';
                                                      }
                                                  """, div);
                }
            }

            SetBreak(InfoPackageValueText);
            SetBreak(ProgressStatusText);
            SetBreak(ProgressPercentText);
            SetBreak(HeaderTitleText);
            SetBreak(UpdateStatusTextBlock);
        }
        catch
        {
        }
    }

    public void UpdateVersionDisplay(MainViewModel vm)
    {
        var showComparison = vm.ShowNewVersionComparison;
        if (VersionArrowText != null)
            VersionArrowText.Visibility = showComparison ? Visibility.Visible : Visibility.Collapsed;
        if (NewVersionBox != null)
            NewVersionBox.Visibility = showComparison ? Visibility.Visible : Visibility.Collapsed;
        if (CurrentVersionBox != null)
            Grid.SetColumnSpan(CurrentVersionBox, showComparison ? 1 : 3);
    }

    public void UpdateProgressBar(double percent)
    {
        if (ColProgressFill == null || ColProgressRemaining == null) return;

        var clamped = Math.Clamp(percent, 0, 100);
        var remaining = Math.Max(0, 100 - clamped);

        ColProgressFill.Width = new GridLength(clamped, GridUnitType.Star);
        ColProgressRemaining.Width = new GridLength(remaining, GridUnitType.Star);
    }
}