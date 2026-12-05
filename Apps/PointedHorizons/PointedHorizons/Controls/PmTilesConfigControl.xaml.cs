using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OpenSilver;
using PointedHorizons.Services;

namespace PointedHorizons.Controls;

public partial class PmTilesConfigControl
{
    public event EventHandler? CloseRequested;
    public event EventHandler? ApplyAndUseRequested;

    private List<PmTileLayerConfig> _workingLayers = [];

    private bool _isCompact;
    private bool _isInternalUpdate;
    private bool _isLoading;

    public PmTilesConfigControl()
    {
        InitializeComponent();
        Loaded += PmTilesConfigControl_Loaded;
        SizeChanged += PmTilesConfigControl_SizeChanged;

        ThemeManager.Current.ThemeChanged += (_, _) => { Dispatcher.BeginInvoke(() => { UpdateTheme(); RebuildBothLists(); }); };

        OfflineDataService.ConfigChanged += (_, _) =>
        {
            if (_isInternalUpdate) return;
            Dispatcher.BeginInvoke(() => RefreshView());
        };

        if (CardBorder != null)
        {
            CardBorder.MouseWheel += (_, e) =>
            {
                if (DialogScrollViewer != null)
                {
                    DialogScrollViewer.ScrollToVerticalOffset(DialogScrollViewer.VerticalOffset - (e.Delta / 2.0));
                    e.Handled = true;
                }
            };
        }

        if (DialogScrollViewer != null)
        {
            DialogScrollViewer.MouseWheel += (_, e) =>
            {
                DialogScrollViewer.ScrollToVerticalOffset(DialogScrollViewer.VerticalOffset - (e.Delta / 2.0));
                e.Handled = true;
            };
        }
    }

    private void PmTilesConfigControl_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize is { Width: > 0, Height: > 0 })
        {
            SetCompactMode(e.NewSize.Width < 600 || e.NewSize.Height < 600);
            if (CardBorder != null)
            {
                CardBorder.MaxHeight = Math.Max(200, e.NewSize.Height - (_isCompact ? 12 : 24));
            }
        }
    }

    public void SetCompactMode(bool isCompact)
    {
        var changed = _isCompact != isCompact;
        _isCompact = isCompact;

        if (CardBorder != null)
        {
            if (isCompact)
            {
                CardBorder.MaxWidth = double.PositiveInfinity;
                CardBorder.HorizontalAlignment = HorizontalAlignment.Stretch;
                CardBorder.Margin = new Thickness(4, 6, 4, 6);
                CardBorder.Padding = new Thickness(12, 10, 12, 10);
            }
            else
            {
                CardBorder.MaxWidth = 520;
                CardBorder.HorizontalAlignment = HorizontalAlignment.Center;
                CardBorder.Margin = new Thickness(8, 10, 8, 10);
                CardBorder.Padding = new Thickness(14, 12, 14, 12);
            }
        }

        if (BtnCloseDialog != null)
        {
            BtnCloseDialog.MinHeight = isCompact ? 44 : 0;
            BtnCloseDialog.MinWidth = isCompact ? 44 : 0;
            BtnCloseDialog.FontSize = isCompact ? 14 : 11;
            BtnCloseDialog.Padding = isCompact ? new Thickness(10, 6, 10, 6) : new Thickness(7, 3, 7, 3);
        }

        if (BtnGrantStoragePermission != null)
        {
            BtnGrantStoragePermission.MinHeight = isCompact ? 44 : 0;
            BtnGrantStoragePermission.Padding = isCompact ? new Thickness(14, 10, 14, 10) : new Thickness(10, 5, 10, 5);
            BtnGrantStoragePermission.FontSize = isCompact ? 12 : 10;
        }

        Button?[] resetBtns = [BtnResetPmTiles, BtnResetDem, BtnResetGpx, BtnClearFilter];
        foreach (var b in resetBtns)
        {
            if (b != null)
            {
                b.MinHeight = isCompact ? 42 : 0;
                b.MinWidth = isCompact ? 72 : 0;
                b.Padding = isCompact ? new Thickness(12, 8, 12, 8) : new Thickness(6, 4, 6, 4);
                b.FontSize = isCompact ? 12 : 10;
            }
        }

        TextBox?[] textboxes = [TxtPmTilesDir, TxtDemDir, TxtGpxDir, TxtLayerFilter];
        foreach (var tb in textboxes)
        {
            if (tb != null)
            {
                tb.MinHeight = isCompact ? 42 : 0;
                tb.Padding = isCompact ? new Thickness(8, 8, 8, 8) : new Thickness(6, 4, 6, 4);
                tb.FontSize = isCompact ? 12 : 11;
            }
        }

        Border?[] displayBorders = [BdPmTilesDirDisplay, BdDemDirDisplay, BdGpxDirDisplay];
        foreach (var bd in displayBorders)
        {
            if (bd != null)
            {
                bd.Padding = isCompact ? new Thickness(10, 8, 10, 8) : new Thickness(8, 6, 8, 6);
            }
        }

        TextBlock?[] displayTexts = [TxtPmTilesDirDisplay, TxtDemDirDisplay, TxtGpxDirDisplay];
        foreach (var dt in displayTexts)
        {
            if (dt != null)
            {
                dt.FontSize = isCompact ? 12 : 11;
            }
        }

        if (BtnRefreshFiles != null)
        {
            BtnRefreshFiles.MinHeight = isCompact ? 42 : 0;
            BtnRefreshFiles.Padding = isCompact ? new Thickness(14, 8, 14, 8) : new Thickness(7, 3, 7, 3);
            BtnRefreshFiles.FontSize = isCompact ? 12 : 10;
        }

        if (CmbStyleFile != null)
        {
            CmbStyleFile.Height = isCompact ? 42 : 28;
            CmbStyleFile.FontSize = isCompact ? 12.5 : 11;
        }

        if (BtnCancel != null)
        {
            BtnCancel.MinHeight = isCompact ? 48 : 0;
            BtnCancel.Padding = isCompact ? new Thickness(16, 10, 16, 10) : new Thickness(10, 5, 10, 5);
            BtnCancel.FontSize = isCompact ? 13 : 11;
        }

        if (BtnSaveOnly != null)
        {
            BtnSaveOnly.MinHeight = isCompact ? 48 : 0;
            BtnSaveOnly.Padding = isCompact ? new Thickness(16, 10, 16, 10) : new Thickness(10, 5, 10, 5);
            BtnSaveOnly.FontSize = isCompact ? 13 : 11;
        }

        if (BtnApplyAndUse != null)
        {
            BtnApplyAndUse.MinHeight = isCompact ? 48 : 0;
            BtnApplyAndUse.Padding = isCompact ? new Thickness(20, 10, 20, 10) : new Thickness(12, 5, 12, 5);
            BtnApplyAndUse.FontSize = isCompact ? 13 : 11;
        }

        if (changed)
        {
            RebuildBothLists();
        }
    }

    private void PmTilesConfigControl_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            UpdateTheme();
            if (CardBorder != null && ActualHeight > 0)
            {
                CardBorder.MaxHeight = Math.Max(200, ActualHeight - (_isCompact ? 12 : 24));
            }
            if (!_isLoading)
            {
                OfflineDataService.ClearLayersCache();
                ShowWithLoading(forceRescan: true);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[PmTilesConfigControl] Loaded error: {ex.Message}");
        }
    }

    private void SetLoadingState(bool isLoading)
    {
        _isLoading = isLoading;
        if (LoadingPanel != null) LoadingPanel.Visibility = isLoading ? Visibility.Visible : Visibility.Collapsed;
        if (DialogScrollViewer != null) DialogScrollViewer.Visibility = isLoading ? Visibility.Collapsed : Visibility.Visible;
        if (Divider4 != null) Divider4.Visibility = isLoading ? Visibility.Collapsed : Visibility.Visible;
        if (FooterButtonsPanel != null) FooterButtonsPanel.Visibility = isLoading ? Visibility.Collapsed : Visibility.Visible;
        if (BtnCancel != null) BtnCancel.IsEnabled = !isLoading;
        if (BtnSaveOnly != null) BtnSaveOnly.IsEnabled = !isLoading;
        if (BtnApplyAndUse != null) BtnApplyAndUse.IsEnabled = !isLoading;
    }

    public void ShowWithLoading(bool forceRescan = false)
    {
        SetLoadingState(true);

        Dispatcher.BeginInvoke(async () =>
        {
            await Task.Delay(35);
            try
            {
                RefreshView(forceRescan);
            }
            finally
            {
                SetLoadingState(false);
            }
        });
    }

    public void RefreshView(bool forceRescan = false)
    {
        try
        {
            TxtPmTilesDir.Text = OfflineDataService.PmTilesDirectory;
            TxtDemDir.Text = OfflineDataService.DemDirectory;
            TxtGpxDir.Text = OfflineDataService.GpxDirectory;

            if (TxtPmTilesDirDisplay != null) TxtPmTilesDirDisplay.Text = OfflineDataService.PmTilesDirectory;
            if (TxtDemDirDisplay != null) TxtDemDirDisplay.Text = OfflineDataService.DemDirectory;
            if (TxtGpxDirDisplay != null) TxtGpxDirDisplay.Text = OfflineDataService.GpxDirectory;

            var canConfig = OfflineDataService.CanConfigurePaths;
            TxtPmTilesDir.IsReadOnly = !canConfig;
            TxtDemDir.IsReadOnly = !canConfig;
            TxtGpxDir.IsReadOnly = !canConfig;
            TxtPmTilesDir.Visibility = canConfig ? Visibility.Visible : Visibility.Collapsed;
            TxtDemDir.Visibility = canConfig ? Visibility.Visible : Visibility.Collapsed;
            TxtGpxDir.Visibility = canConfig ? Visibility.Visible : Visibility.Collapsed;
            if (BdPmTilesDirDisplay != null) BdPmTilesDirDisplay.Visibility = canConfig ? Visibility.Collapsed : Visibility.Visible;
            if (BdDemDirDisplay != null) BdDemDirDisplay.Visibility = canConfig ? Visibility.Collapsed : Visibility.Visible;
            if (BdGpxDirDisplay != null) BdGpxDirDisplay.Visibility = canConfig ? Visibility.Collapsed : Visibility.Visible;
            BtnResetPmTiles.Visibility = canConfig ? Visibility.Visible : Visibility.Collapsed;
            BtnResetDem.Visibility = canConfig ? Visibility.Visible : Visibility.Collapsed;
            BtnResetGpx.Visibility = canConfig ? Visibility.Visible : Visibility.Collapsed;

            var hasStoragePermission = StoragePermissionBridge.HasAllFilesAccess?.Invoke() ?? true;
            if (PermissionWarningBorder != null)
            {
                PermissionWarningBorder.Visibility = hasStoragePermission ? Visibility.Collapsed : Visibility.Visible;
            }

            if (!hasStoragePermission)
            {
                TxtStorageHint.Text =
                    "⚠️ Action needed: Android is restricting Pointed Horizons from accessing files placed in public storage. Please tap 'Grant All Files Access' above.";
            }
            else if (OfflineDataService.IsAndroid)
            {
                TxtStorageHint.Text =
                    "📱 Android: Folders are located in Documents/PointedHorizons. Connect via USB or use a file manager to add files.";
            }
            else
            {
                TxtStorageHint.Text =
                    "Downloaded DEMs are automatically cached here. You can also add offline .hgt or .zip files directly.";
            }

            var demCount = OfflineDataService.GetLocalDemFileCount();
            var peaksCount = OfflineDataService.GetLocalPeaksFileCount();
            if (demCount > 0)
            {
                TxtDemStatus.Text = peaksCount > 0
                    ? $"✓ {demCount} local DEM tile{(demCount == 1 ? "" : "s")} and {peaksCount} companion peak file{(peaksCount == 1 ? "" : "s")} found"
                    : $"✓ {demCount} local DEM tile{(demCount == 1 ? "" : "s")} found (0 companion .peaks.gpx files found)";
            }
            else
            {
                TxtDemStatus.Text = peaksCount > 0
                    ? $"No local DEM files found ({peaksCount} companion .peaks.gpx file{(peaksCount == 1 ? "" : "s")} found)"
                    : "No local DEM files currently in folder (network DEMs will be cached when loaded)";
            }

            _workingLayers =
            [
                .. OfflineDataService.GetConfiguredLayers(forceRescan).Select(l => new PmTileLayerConfig
                {
                    FileName = l.FileName,
                    IsEnabled = l.IsEnabled,
                    Opacity = l.Opacity,
                    Order = l.Order
                }).OrderBy(l => l.Order)
            ];

            // Populate Style Files
            var availableStyles = OfflineDataService.GetAvailableStyleFiles();
            if (CmbStyleFile != null)
            {
                CmbStyleFile.Items.Clear();
                CmbStyleFile.Items.Add(OfflineDataService.DefaultAutoStyleDisplayName);
                CmbStyleFile.Items.Add(OfflineDataService.DefaultStyleDisplayName);
                CmbStyleFile.Items.Add(OfflineDataService.DefaultDarkStyleDisplayName);

                var customStyles = availableStyles
                    .Where(s => !s.Equals(OfflineDataService.DefaultStyleFileName, StringComparison.OrdinalIgnoreCase) &&
                                !s.Equals(OfflineDataService.DefaultDarkStyleFileName, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                for (var i = 0; i < customStyles.Count; i++)
                {
                    var styleName = customStyles[i];
                    var styleVersion = OfflineDataService.GetStyleFileVersion(styleName);
                    var styleDisplay = styleVersion > 0 ? $"{styleName} (v{styleVersion})" : styleName;
                    CmbStyleFile.Items.Add(styleDisplay);
                }

                CmbStyleFile.Items.Add(OfflineDataService.NoStyleOptionName);

                var selectedStyleIndex = 0;
                var rawSetting = OfflineDataService.StyleSetting;
                if (string.Equals(rawSetting, "none", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(rawSetting, OfflineDataService.NoStyleOptionName, StringComparison.OrdinalIgnoreCase))
                {
                    selectedStyleIndex = CmbStyleFile.Items.Count - 1;
                }
                else if (string.Equals(rawSetting, OfflineDataService.LightStyleSettingValue, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(rawSetting, OfflineDataService.DefaultStyleFileName, StringComparison.OrdinalIgnoreCase))
                {
                    selectedStyleIndex = 1;
                }
                else if (string.Equals(rawSetting, OfflineDataService.DarkStyleSettingValue, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(rawSetting, OfflineDataService.DefaultDarkStyleFileName, StringComparison.OrdinalIgnoreCase))
                {
                    selectedStyleIndex = 2;
                }
                else if (string.Equals(rawSetting, OfflineDataService.AutoStyleSettingValue, StringComparison.OrdinalIgnoreCase) ||
                         string.IsNullOrEmpty(rawSetting) ||
                         rawSetting.StartsWith("Default (Auto", StringComparison.OrdinalIgnoreCase) ||
                         rawSetting.StartsWith("Default (topo_style.json", StringComparison.OrdinalIgnoreCase))
                {
                    selectedStyleIndex = 0;
                }
                else
                {
                    var matchIdx = customStyles.FindIndex(s => string.Equals(s, rawSetting, StringComparison.OrdinalIgnoreCase));
                    selectedStyleIndex = matchIdx >= 0 ? matchIdx + 3 : 0;
                }

                CmbStyleFile.SelectedIndex = selectedStyleIndex;
            }

            if (TxtStyleFoundCount != null)
            {
                var customCount = availableStyles.Count(s => !s.Equals(OfflineDataService.DefaultStyleFileName, StringComparison.OrdinalIgnoreCase) &&
                                                             !s.Equals(OfflineDataService.DefaultDarkStyleFileName, StringComparison.OrdinalIgnoreCase));
                TxtStyleFoundCount.Text = customCount > 0
                    ? $"({customCount} additional style file{(customCount == 1 ? "" : "s")} found)"
                    : "(Default auto light/dark style active)";
            }

            RebuildBothLists();
            UpdateTheme(ThemeManager.Current.IsDark);
            ApplyWordBreakStyles();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[PmTilesConfigControl] RefreshView error: {ex.Message}");
        }
    }

    private void ApplyWordBreakStyles()
    {
        try
        {
            Interop.ExecuteJavaScriptVoid(@"
                (function(el1, el2, el3) {
                    [el1, el2, el3].forEach(function(el) {
                        if (el) {
                            var target = el.tagName === 'INPUT' || el.tagName === 'TEXTAREA' ? el : (el.querySelector('input, textarea') || el);
                            if (target && target.style) {
                                target.style.wordBreak = 'break-all';
                                target.style.overflowWrap = 'anywhere';
                                target.style.whiteSpace = 'pre-wrap';
                            }
                        }
                    });
                })($0, $1, $2);
            ", TxtPmTilesDir, TxtDemDir, TxtGpxDir);
        }
        catch { }
    }

    private void RebuildBothLists()
    {
        try
        {
            var availableFiles = OfflineDataService.GetAvailablePmTileFiles();
            RebuildSelectedLayersList(availableFiles);
            RebuildAvailableFilesList(availableFiles);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[PmTilesConfigControl] RebuildBothLists error: {ex.Message}");
        }
    }

    private record LayerRowControls(Button BtnUp, Button BtnDown);

    private void RebuildSelectedLayersList(List<PmTileFileInfo>? availableFiles = null)
    {
        if (LayersListPanel == null) return;
        LayersListPanel.Children.Clear();

        try
        {
            if (TxtSectionLayers != null)
            {
                TxtSectionLayers.Text = $"SELECTED PMTILES LAYERS ({_workingLayers.Count})";
            }

            if (_workingLayers.Count == 0)
            {
                if (NoSelectedLayersBorder != null) NoSelectedLayersBorder.Visibility = Visibility.Visible;
                return;
            }

            if (NoSelectedLayersBorder != null) NoSelectedLayersBorder.Visibility = Visibility.Collapsed;

            availableFiles ??= OfflineDataService.GetAvailablePmTileFiles();

            var tm = ThemeManager.Current;
            var pillStyle = TryFindResource("PillButtonStyle") as Style;

            for (var i = 0; i < _workingLayers.Count; i++)
            {
                var layer = _workingLayers[i];
                var fileInfo = availableFiles.FirstOrDefault(f =>
                    string.Equals(f.FileName, layer.FileName, StringComparison.OrdinalIgnoreCase));

                var rowBorder = CreateSelectedLayerRow(layer, fileInfo, pillStyle, tm);
                LayersListPanel.Children.Add(rowBorder);
            }

            UpdateSelectedLayerRowButtons();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[PmTilesConfigControl] RebuildSelectedLayersList error: {ex.Message}");
        }
    }

    private Border CreateSelectedLayerRow(PmTileLayerConfig layer, PmTileFileInfo? fileInfo, Style? pillStyle, ThemeManager tm)
    {
        var rowBorder = new Border
        {
            BorderThickness = new Thickness(1),
            BorderBrush = tm.MapOverlayBorder,
            Background = tm.MapOverlayBackground,
            CornerRadius = new CornerRadius(6),
            Padding = _isCompact ? new Thickness(10, 8, 10, 8) : new Thickness(8, 6, 8, 6),
            Margin = _isCompact ? new Thickness(0, 4, 0, 6) : new Thickness(0, 2, 0, 4)
        };

        // 1. File Name & Size
        var namePanel = new StackPanel
            { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center };
        var txtName = new TextBlock
        {
            Text = layer.FileName,
            FontSize = _isCompact ? 13 : 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = tm.TextPrimary,
            TextTrimming = _isCompact ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            TextWrapping = _isCompact ? TextWrapping.Wrap : TextWrapping.NoWrap
        };
        var txtSize = new TextBlock
        {
            Text = fileInfo != null
                ? (fileInfo.IsValidArchive
                    ? $"Size: {fileInfo.FormattedSize}"
                    : $"⚠️ {fileInfo.ArchiveFormatError} ({fileInfo.FormattedSize})")
                : "⚠️ File not found in directory",
            FontSize = _isCompact ? 11 : 10,
            Foreground = (fileInfo == null || !fileInfo.IsValidArchive)
                ? new SolidColorBrush(Color.FromArgb(255, 239, 68, 68))
                : tm.TextSecondary,
            TextTrimming = _isCompact ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            TextWrapping = _isCompact ? TextWrapping.Wrap : TextWrapping.NoWrap,
            Margin = new Thickness(0, 2, 0, 0)
        };
        namePanel.Children.Add(txtName);
        namePanel.Children.Add(txtSize);

        // 2. Opacity Selector Button (cycles 100% -> 75% -> 50% -> 25%)
        var btnOpacity = new Button
        {
            Content = $"{(int)(layer.Opacity * 100)}%",
            Style = pillStyle,
            Padding = _isCompact ? new Thickness(8, 6, 8, 6) : new Thickness(6, 2, 6, 2),
            MinHeight = _isCompact ? 44 : 0,
            MinWidth = _isCompact ? 50 : 0,
            Margin = _isCompact ? new Thickness(2, 0, 4, 0) : new Thickness(4, 0, 6, 0),
            FontSize = _isCompact ? 12 : 10,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTipService.SetToolTip(btnOpacity, "Click to cycle layer opacity (100% / 75% / 50% / 25%)");
        btnOpacity.Click += (_, _) =>
        {
            if (layer.Opacity >= 0.95) layer.Opacity = 0.75;
            else if (layer.Opacity >= 0.7) layer.Opacity = 0.50;
            else if (layer.Opacity >= 0.45) layer.Opacity = 0.25;
            else layer.Opacity = 1.0;

            btnOpacity.Content = $"{(int)(layer.Opacity * 100)}%";
            PersistSelectedLayers();
        };

        // 3. Touch-Friendly Visibility Toggle Pill (replaces small CheckBox)
        var btnVisibility = new Button
        {
            Style = pillStyle,
            Padding = _isCompact ? new Thickness(12, 8, 12, 8) : new Thickness(8, 3, 8, 3),
            MinHeight = _isCompact ? 44 : 24,
            MinWidth = _isCompact ? 78 : 68,
            Margin = _isCompact ? new Thickness(0, 0, 4, 0) : new Thickness(0, 0, 8, 0),
            FontSize = _isCompact ? 12 : 10,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center
        };

        void ApplyVisibilityVisuals()
        {
            var currentTm = ThemeManager.Current;
            if (layer.IsEnabled)
            {
                btnVisibility.Content = "✓ Visible";
                btnVisibility.Background = currentTm.ButtonActiveBackground;
                btnVisibility.BorderBrush = currentTm.ButtonActiveBorder;
                btnVisibility.Foreground = currentTm.ButtonActiveForeground;
                btnVisibility.FontWeight = FontWeights.SemiBold;
                namePanel.Opacity = 1.0;
                btnOpacity.Opacity = 1.0;
            }
            else
            {
                btnVisibility.Content = "Hidden";
                btnVisibility.Background = currentTm.ButtonInactiveBackground;
                btnVisibility.BorderBrush = currentTm.ButtonInactiveBorder;
                btnVisibility.Foreground = currentTm.TextSecondary;
                btnVisibility.FontWeight = FontWeights.Normal;
                namePanel.Opacity = 0.55;
                btnOpacity.Opacity = 0.6;
            }
        }

        ApplyVisibilityVisuals();
        btnVisibility.Click += (_, _) =>
        {
            layer.IsEnabled = !layer.IsEnabled;
            ApplyVisibilityVisuals();
            PersistSelectedLayers();
        };
        ToolTipService.SetToolTip(btnVisibility, "Tap to toggle layer visibility");

        // 4. Action Buttons: Up (▲), Down (▼), Remove (✕)
        var actionPanel = new StackPanel
            { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        var btnUp = new Button
        {
            Content = "▲",
            Style = pillStyle,
            Padding = _isCompact ? new Thickness(10, 6, 10, 6) : new Thickness(5, 2, 5, 2),
            MinHeight = _isCompact ? 44 : 0,
            MinWidth = _isCompact ? 40 : 0,
            Margin = _isCompact ? new Thickness(1, 0, 3, 0) : new Thickness(1, 0, 2, 0),
            FontSize = _isCompact ? 14 : 9,
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTipService.SetToolTip(btnUp, "Move layer up in drawing order");
        btnUp.Click += (_, _) => MoveSelectedLayer(rowBorder, -1);

        var btnDown = new Button
        {
            Content = "▼",
            Style = pillStyle,
            Padding = _isCompact ? new Thickness(10, 6, 10, 6) : new Thickness(5, 2, 5, 2),
            MinHeight = _isCompact ? 44 : 0,
            MinWidth = _isCompact ? 40 : 0,
            Margin = _isCompact ? new Thickness(1, 0, 3, 0) : new Thickness(1, 0, 2, 0),
            FontSize = _isCompact ? 14 : 9,
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTipService.SetToolTip(btnDown, "Move layer down in drawing order");
        btnDown.Click += (_, _) => MoveSelectedLayer(rowBorder, 1);

        var btnRemove = new Button
        {
            Content = "✕",
            Style = pillStyle,
            Padding = _isCompact ? new Thickness(10, 6, 10, 6) : new Thickness(6, 2, 6, 2),
            MinHeight = _isCompact ? 44 : 0,
            MinWidth = _isCompact ? 40 : 0,
            Margin = _isCompact ? new Thickness(3, 0, 0, 0) : new Thickness(3, 0, 0, 0),
            FontSize = _isCompact ? 13 : 10,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromArgb(255, 239, 68, 68)),
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTipService.SetToolTip(btnRemove, "Remove layer from selected list");
        btnRemove.Click += (_, _) => RemoveSelectedLayer(layer, rowBorder);

        actionPanel.Children.Add(btnUp);
        actionPanel.Children.Add(btnDown);
        actionPanel.Children.Add(btnRemove);

        if (_isCompact)
        {
            // On mobile: 2-line layout
            // Line 1: File name & size on top (can wrap across multiple lines if needed)
            // Line 2: Touch-friendly controls (Visibility pill, Opacity button, Up, Down, Remove)
            var stack = new StackPanel { Orientation = Orientation.Vertical };
            namePanel.Margin = new Thickness(0, 0, 0, 8);
            stack.Children.Add(namePanel);

            var controlsGrid = new Grid();
            controlsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // Visibility toggle
            controlsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // Spacer
            controlsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // Opacity
            controlsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // Action Buttons

            Grid.SetColumn(btnVisibility, 0);
            controlsGrid.Children.Add(btnVisibility);

            Grid.SetColumn(btnOpacity, 2);
            controlsGrid.Children.Add(btnOpacity);

            Grid.SetColumn(actionPanel, 3);
            controlsGrid.Children.Add(actionPanel);

            stack.Children.Add(controlsGrid);
            rowBorder.Child = stack;
        }
        else
        {
            // On desktop: 1-line layout
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Grid.SetColumn(btnVisibility, 0);
            grid.Children.Add(btnVisibility);

            Grid.SetColumn(namePanel, 1);
            grid.Children.Add(namePanel);

            Grid.SetColumn(btnOpacity, 2);
            grid.Children.Add(btnOpacity);

            Grid.SetColumn(actionPanel, 3);
            grid.Children.Add(actionPanel);

            rowBorder.Child = grid;
        }

        rowBorder.Tag = new LayerRowControls(btnUp, btnDown);
        return rowBorder;
    }

    private void MoveSelectedLayer(Border rowBorder, int direction)
    {
        if (LayersListPanel == null) return;
        var currentIndex = LayersListPanel.Children.IndexOf(rowBorder);
        if (currentIndex < 0) return;
        var targetIndex = currentIndex + direction;
        if (targetIndex < 0 || targetIndex >= _workingLayers.Count) return;

        // Swap in data list
        var temp = _workingLayers[currentIndex];
        _workingLayers[currentIndex] = _workingLayers[targetIndex];
        _workingLayers[targetIndex] = temp;

        PersistSelectedLayers();

        // Move row in UI panel in-place
        LayersListPanel.Children.RemoveAt(currentIndex);
        LayersListPanel.Children.Insert(targetIndex, rowBorder);

        UpdateSelectedLayerRowButtons();
    }

    private void RemoveSelectedLayer(PmTileLayerConfig layer, Border rowBorder)
    {
        if (LayersListPanel == null) return;
        _workingLayers.Remove(layer);
        LayersListPanel.Children.Remove(rowBorder);

        PersistSelectedLayers();

        if (TxtSectionLayers != null)
        {
            TxtSectionLayers.Text = $"SELECTED PMTILES LAYERS ({_workingLayers.Count})";
        }

        if (NoSelectedLayersBorder != null)
        {
            NoSelectedLayersBorder.Visibility = _workingLayers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        UpdateSelectedLayerRowButtons();
        RebuildAvailableFilesList();
    }

    private void AddSelectedLayer(PmTileFileInfo targetFile)
    {
        var newLayer = new PmTileLayerConfig
        {
            FileName = targetFile.FileName,
            IsEnabled = true,
            Opacity = 1.0,
            Order = _workingLayers.Count
        };
        _workingLayers.Add(newLayer);

        PersistSelectedLayers();

        if (LayersListPanel != null)
        {
            var tm = ThemeManager.Current;
            var pillStyle = TryFindResource("PillButtonStyle") as Style;
            var newRow = CreateSelectedLayerRow(newLayer, targetFile, pillStyle, tm);
            LayersListPanel.Children.Add(newRow);
        }

        if (TxtSectionLayers != null)
        {
            TxtSectionLayers.Text = $"SELECTED PMTILES LAYERS ({_workingLayers.Count})";
        }

        if (NoSelectedLayersBorder != null)
        {
            NoSelectedLayersBorder.Visibility = Visibility.Collapsed;
        }

        UpdateSelectedLayerRowButtons();
        RebuildAvailableFilesList();
    }

    private void PersistSelectedLayers()
    {
        _isInternalUpdate = true;
        try
        {
            for (var k = 0; k < _workingLayers.Count; k++)
            {
                _workingLayers[k].Order = k;
            }
            OfflineDataService.SaveConfiguredLayers(_workingLayers);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[PmTilesConfigControl] PersistSelectedLayers error: {ex.Message}");
        }
        finally
        {
            _isInternalUpdate = false;
        }
    }

    private void UpdateSelectedLayerRowButtons()
    {
        if (LayersListPanel == null) return;
        var count = LayersListPanel.Children.Count;
        for (var i = 0; i < count; i++)
        {
            if (LayersListPanel.Children[i] is Border border && border.Tag is LayerRowControls controls)
            {
                controls.BtnUp.IsEnabled = (i > 0);
                controls.BtnDown.IsEnabled = (i < count - 1);
            }
        }
    }

    private void RebuildAvailableFilesList(List<PmTileFileInfo>? availableFiles = null)
    {
        if (AvailableFilesListPanel == null) return;
        AvailableFilesListPanel.Children.Clear();

        try
        {
            availableFiles ??= OfflineDataService.GetAvailablePmTileFiles();

            // Filter out files that are already in _workingLayers
            var unselectedFiles = availableFiles
                .Where(f => !_workingLayers.Any(l => string.Equals(l.FileName, f.FileName, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(f => f.FileName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (TxtAvailableCount != null)
            {
                TxtAvailableCount.Text = $"({unselectedFiles.Count} available)";
            }

            var filter = TxtLayerFilter?.Text?.Trim();
            var displayList = string.IsNullOrEmpty(filter)
                ? unselectedFiles
                : unselectedFiles.Where(f => f.FileName.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();

            if (displayList.Count == 0)
            {
                if (NoAvailableFilesBorder != null)
                {
                    NoAvailableFilesBorder.Visibility = Visibility.Visible;
                    if (TxtNoAvailableFiles != null)
                    {
                        TxtNoAvailableFiles.Text = unselectedFiles.Count == 0
                            ? "All discovered PMTiles files are currently in your selected layers."
                            : $"No available files match '{filter}'.";
                    }
                }
                return;
            }

            if (NoAvailableFilesBorder != null)
            {
                NoAvailableFilesBorder.Visibility = Visibility.Collapsed;
            }

            var tm = ThemeManager.Current;
            var pillStyle = TryFindResource("PillButtonStyle") as Style;

            foreach (var fileInfo in displayList)
            {
                var targetFile = fileInfo;
                var rowBorder = new Border
                {
                    BorderThickness = new Thickness(1),
                    BorderBrush = tm.MapOverlayBorder,
                    Background = tm.MapOverlayBackground,
                    CornerRadius = new CornerRadius(6),
                    Padding = _isCompact ? new Thickness(10, 8, 10, 8) : new Thickness(8, 6, 8, 6),
                    Margin = _isCompact ? new Thickness(0, 4, 0, 6) : new Thickness(0, 2, 0, 4)
                };

                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                // 1. File Name & Size
                var namePanel = new StackPanel
                    { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center };
                var txtName = new TextBlock
                {
                    Text = targetFile.FileName,
                    FontSize = _isCompact ? 13 : 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = tm.TextPrimary,
                    TextTrimming = _isCompact ? TextTrimming.None : TextTrimming.CharacterEllipsis,
                    TextWrapping = _isCompact ? TextWrapping.Wrap : TextWrapping.NoWrap
                };
                var txtSize = new TextBlock
                {
                    Text = targetFile.IsValidArchive
                        ? $"Size: {targetFile.FormattedSize}"
                        : $"⚠️ {targetFile.ArchiveFormatError} ({targetFile.FormattedSize})",
                    FontSize = _isCompact ? 11 : 10,
                    Foreground = !targetFile.IsValidArchive
                        ? new SolidColorBrush(Color.FromArgb(255, 239, 68, 68))
                        : tm.TextSecondary,
                    TextTrimming = _isCompact ? TextTrimming.None : TextTrimming.CharacterEllipsis,
                    TextWrapping = _isCompact ? TextWrapping.Wrap : TextWrapping.NoWrap
                };
                namePanel.Children.Add(txtName);
                namePanel.Children.Add(txtSize);
                Grid.SetColumn(namePanel, 0);
                grid.Children.Add(namePanel);

                // 2. Add Button
                var btnAdd = new Button
                {
                    Content = "➕ Add",
                    Style = pillStyle,
                    Padding = _isCompact ? new Thickness(14, 8, 14, 8) : new Thickness(8, 4, 8, 4),
                    MinHeight = _isCompact ? 42 : 0,
                    MinWidth = _isCompact ? 60 : 0,
                    Margin = _isCompact ? new Thickness(6, 0, 0, 0) : new Thickness(6, 0, 0, 0),
                    FontSize = _isCompact ? 12 : 10,
                    FontWeight = FontWeights.SemiBold
                };
                ToolTipService.SetToolTip(btnAdd, "Add file to selected layers");
                btnAdd.Click += (_, _) => AddSelectedLayer(targetFile);
                Grid.SetColumn(btnAdd, 1);
                grid.Children.Add(btnAdd);

                rowBorder.Child = grid;
                AvailableFilesListPanel.Children.Add(rowBorder);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[PmTilesConfigControl] RebuildAvailableFilesList error: {ex.Message}");
        }
    }

    private void BtnGrantStoragePermission_Click(object sender, RoutedEventArgs e)
    {
        StoragePermissionBridge.RequestAllFilesAccess?.Invoke();
    }

    private void BtnRefreshFiles_Click(object sender, RoutedEventArgs e)
    {
        PersistSelectedLayers();
        OfflineDataService.EnsureDirectoriesExist();
        OfflineDataService.ClearLayersCache();
        ShowWithLoading(forceRescan: true);
    }

    private void TxtLayerFilter_TextChanged(object sender, TextChangedEventArgs e)
    {
        RebuildAvailableFilesList();
    }

    private void BtnClearFilter_Click(object sender, RoutedEventArgs e)
    {
        if (TxtLayerFilter != null)
        {
            TxtLayerFilter.Text = string.Empty;
        }
    }

    private void BtnResetPmTiles_Click(object sender, RoutedEventArgs e)
    {
        TxtPmTilesDir.Text = OfflineDataService.DefaultPhotinoPmTilesDir;
    }

    private void BtnResetDem_Click(object sender, RoutedEventArgs e)
    {
        TxtDemDir.Text = OfflineDataService.DefaultPhotinoDemDir;
    }

    private void BtnResetGpx_Click(object sender, RoutedEventArgs e)
    {
        TxtGpxDir.Text = OfflineDataService.DefaultPhotinoGpxDir;
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void BtnSaveOnly_Click(object sender, RoutedEventArgs e)
    {
        SaveData();
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void BtnApplyAndUse_Click(object sender, RoutedEventArgs e)
    {
        SaveData();
        ApplyAndUseRequested?.Invoke(this, EventArgs.Empty);
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void SaveData()
    {
        if (OfflineDataService.CanConfigurePaths)
        {
            OfflineDataService.SetCustomPaths(TxtPmTilesDir.Text, TxtDemDir.Text, TxtGpxDir.Text);
        }

        // Save selected style file
        if (CmbStyleFile is { SelectedItem: string selectedStyle } &&
            !string.IsNullOrWhiteSpace(selectedStyle))
        {
            if (selectedStyle.StartsWith("Default (Auto", StringComparison.OrdinalIgnoreCase))
            {
                OfflineDataService.SetSelectedStyleFile(OfflineDataService.AutoStyleSettingValue);
            }
            else if (selectedStyle.StartsWith("Default Light", StringComparison.OrdinalIgnoreCase) ||
                     selectedStyle.Equals(OfflineDataService.DefaultStyleFileName, StringComparison.OrdinalIgnoreCase))
            {
                OfflineDataService.SetSelectedStyleFile(OfflineDataService.LightStyleSettingValue);
            }
            else if (selectedStyle.StartsWith("Default Dark", StringComparison.OrdinalIgnoreCase) ||
                     selectedStyle.Equals(OfflineDataService.DefaultDarkStyleFileName, StringComparison.OrdinalIgnoreCase))
            {
                OfflineDataService.SetSelectedStyleFile(OfflineDataService.DarkStyleSettingValue);
            }
            else if (selectedStyle.Equals(OfflineDataService.NoStyleOptionName, StringComparison.OrdinalIgnoreCase) ||
                     selectedStyle.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                OfflineDataService.SetSelectedStyleFile("none");
            }
            else if (!selectedStyle.StartsWith("(", StringComparison.Ordinal))
            {
                var actualFileName = selectedStyle;
                var vParen = actualFileName.LastIndexOf(" (v", StringComparison.OrdinalIgnoreCase);
                if (vParen > 0 && actualFileName.EndsWith(")", StringComparison.Ordinal))
                {
                    actualFileName = actualFileName.Substring(0, vParen).Trim();
                }
                OfflineDataService.SetSelectedStyleFile(actualFileName);
            }
            else
            {
                OfflineDataService.SetSelectedStyleFile(OfflineDataService.AutoStyleSettingValue);
            }
        }
        else
        {
            OfflineDataService.SetSelectedStyleFile(OfflineDataService.AutoStyleSettingValue);
        }

        for (var i = 0; i < _workingLayers.Count; i++)
        {
            _workingLayers[i].Order = i;
        }

        OfflineDataService.SaveConfiguredLayers(_workingLayers);
    }

    public void UpdateTheme(bool _ = false)
    {
        var tm = ThemeManager.Current;

        if (CardBorder != null)
        {
            CardBorder.Background = tm.HeaderBackground;
            CardBorder.BorderBrush = tm.HeaderBorder;
        }

        if (Divider1 != null) Divider1.Background = tm.HeaderBorder;
        if (Divider2 != null) Divider2.Background = tm.HeaderBorder;
        if (Divider3 != null) Divider3.Background = tm.HeaderBorder;
        if (DividerLayers != null) DividerLayers.Background = tm.HeaderBorder;
        if (Divider4 != null) Divider4.Background = tm.HeaderBorder;

        if (TxtDialogTitle != null) TxtDialogTitle.Foreground = tm.TextPrimary;
        if (TxtSectionFolders != null) TxtSectionFolders.Foreground = tm.Accent;
        if (TxtLabelPmTilesDir != null) TxtLabelPmTilesDir.Foreground = tm.TextPrimary;
        if (TxtLabelDemDir != null) TxtLabelDemDir.Foreground = tm.TextPrimary;
        if (TxtLabelGpxDir != null) TxtLabelGpxDir.Foreground = tm.TextPrimary;
        if (TxtLoadingStatus != null) TxtLoadingStatus.Foreground = tm.TextPrimary;
        if (TxtSectionLayers != null) TxtSectionLayers.Foreground = tm.Accent;
        if (TxtSectionAvailable != null) TxtSectionAvailable.Foreground = tm.Accent;
        if (TxtAvailableCount != null) TxtAvailableCount.Foreground = tm.TextSecondary;
        if (TxtAvailableInstructions != null) TxtAvailableInstructions.Foreground = tm.TextSecondary;
        if (TxtSectionStyle != null) TxtSectionStyle.Foreground = tm.Accent;
        if (TxtLayerInstructions != null) TxtLayerInstructions.Foreground = tm.TextSecondary;
        if (TxtStyleInstructions != null) TxtStyleInstructions.Foreground = tm.TextSecondary;
        if (TxtStyleFoundCount != null) TxtStyleFoundCount.Foreground = tm.TextSecondary;

        if (CmbStyleFile != null)
        {
            CmbStyleFile.Background = tm.ButtonInactiveBackground;
            CmbStyleFile.Foreground = tm.TextPrimary;
            CmbStyleFile.BorderBrush = tm.ButtonInactiveBorder;
        }

        if (TxtPmTilesDir != null)
        {
            TxtPmTilesDir.Background = tm.ButtonInactiveBackground;
            TxtPmTilesDir.Foreground = tm.TextPrimary;
            TxtPmTilesDir.BorderBrush = tm.ButtonInactiveBorder;
        }

        if (TxtDemDir != null)
        {
            TxtDemDir.Background = tm.ButtonInactiveBackground;
            TxtDemDir.Foreground = tm.TextPrimary;
            TxtDemDir.BorderBrush = tm.ButtonInactiveBorder;
        }

        if (TxtGpxDir != null)
        {
            TxtGpxDir.Background = tm.ButtonInactiveBackground;
            TxtGpxDir.Foreground = tm.TextPrimary;
            TxtGpxDir.BorderBrush = tm.ButtonInactiveBorder;
        }

        Border?[] displayBorders = [BdPmTilesDirDisplay, BdDemDirDisplay, BdGpxDirDisplay];
        foreach (var bd in displayBorders)
        {
            if (bd != null)
            {
                bd.Background = tm.ButtonInactiveBackground;
                bd.BorderBrush = tm.ButtonInactiveBorder;
            }
        }

        TextBlock?[] displayTexts = [TxtPmTilesDirDisplay, TxtDemDirDisplay, TxtGpxDirDisplay];
        foreach (var dt in displayTexts)
        {
            if (dt != null) dt.Foreground = tm.TextPrimary;
        }

        if (TxtLayerFilter != null)
        {
            TxtLayerFilter.Background = tm.ButtonInactiveBackground;
            TxtLayerFilter.Foreground = tm.TextPrimary;
            TxtLayerFilter.BorderBrush = tm.ButtonInactiveBorder;
        }

        if (StorageInfoBadge != null)
        {
            StorageInfoBadge.Background = tm.MapOverlayBackground;
            StorageInfoBadge.BorderBrush = tm.MapOverlayBorder;
        }

        if (TxtDemStatus != null) TxtDemStatus.Foreground = tm.TextPrimary;
        if (TxtStorageHint != null) TxtStorageHint.Foreground = tm.TextSecondary;

        if (NoSelectedLayersBorder != null)
        {
            NoSelectedLayersBorder.Background = tm.MapOverlayBackground;
            NoSelectedLayersBorder.BorderBrush = tm.MapOverlayBorder;
        }

        if (TxtNoSelectedLayers != null) TxtNoSelectedLayers.Foreground = tm.TextSecondary;

        if (NoAvailableFilesBorder != null)
        {
            NoAvailableFilesBorder.Background = tm.MapOverlayBackground;
            NoAvailableFilesBorder.BorderBrush = tm.MapOverlayBorder;
        }

        if (TxtNoAvailableFiles != null) TxtNoAvailableFiles.Foreground = tm.TextSecondary;

        if (PermissionWarningBorder != null)
        {
            PermissionWarningBorder.Background = tm.IsDark
                ? new SolidColorBrush(Color.FromArgb(45, 245, 158, 11))
                : new SolidColorBrush(Color.FromArgb(35, 245, 158, 11));
            PermissionWarningBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(180, 245, 158, 11));
        }

        if (TxtPermissionWarningTitle != null)
        {
            TxtPermissionWarningTitle.Foreground = new SolidColorBrush(Color.FromArgb(255, 245, 158, 11));
        }

        if (TxtPermissionWarningMsg != null)
        {
            TxtPermissionWarningMsg.Foreground = tm.TextPrimary;
        }

        if (BtnGrantStoragePermission != null)
        {
            BtnGrantStoragePermission.Background = new SolidColorBrush(Color.FromArgb(230, 217, 119, 6));
            BtnGrantStoragePermission.Foreground = new SolidColorBrush(Colors.White);
        }

        if (BtnApplyAndUse != null)
        {
            BtnApplyAndUse.Background = tm.Accent;
            BtnApplyAndUse.Foreground = new SolidColorBrush(Colors.White);
        }
    }
}