using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OpenSilver;
using PointedWaymarks.Services;

namespace PointedWaymarks.Controls;

public partial class PmTilesSettingsControl : UserControl
{
    public event EventHandler? CloseRequested;
    public event EventHandler? ApplyAndUseRequested;

    private const string NoStyleOptionName = "No Style (Raw Layers)";

    private List<PmTileLayerConfig> _workingLayers = [];
    private bool _isInternalUpdate;
    private bool _isLoading;

    public PmTilesSettingsControl()
    {
        InitializeComponent();
        Loaded += PmTilesSettingsControl_Loaded;

        ThemeManager.Current.ThemeChanged += (_, _) =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                UpdateTheme();
                RebuildBothLists();
            });
        };

        OfflineDataService.ConfigChanged += (_, _) =>
        {
            if (_isInternalUpdate || _isLoading) return;
            Dispatcher.BeginInvoke(() => RefreshView());
        };
    }

    private void PmTilesSettingsControl_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            UpdateTheme();
            if (!_isLoading)
            {
                OfflineDataService.ClearLayersCache();
                ShowWithLoading(forceRescan: true);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[PmTilesSettingsControl] Loaded error: {ex.Message}");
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
            if (forceRescan)
            {
                OfflineDataService.ClearLayersCache();
            }

            // 1. Style file ComboBox
            var availableStyles = OfflineDataService.GetAvailableStyleFiles();
            var customStyles = availableStyles
                .Where(s => !s.Equals(OfflineDataService.DefaultStyleFileName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (CmbStyleFile != null)
            {
                CmbStyleFile.Items.Clear();
                CmbStyleFile.Items.Add($"Default: {OfflineDataService.DefaultStyleFileName}");
                foreach (var cs in customStyles)
                {
                    CmbStyleFile.Items.Add(cs);
                }
                CmbStyleFile.Items.Add(NoStyleOptionName);

                var rawSetting = OfflineDataService.SelectedStyleFile;
                int selectedStyleIndex = 0;
                if (string.Equals(rawSetting, "none", StringComparison.OrdinalIgnoreCase))
                {
                    selectedStyleIndex = CmbStyleFile.Items.Count - 1;
                }
                else if (!string.IsNullOrEmpty(rawSetting))
                {
                    var matchIdx = customStyles.FindIndex(s => string.Equals(s, rawSetting, StringComparison.OrdinalIgnoreCase));
                    selectedStyleIndex = matchIdx >= 0 ? matchIdx + 1 : 0;
                }
                CmbStyleFile.SelectedIndex = selectedStyleIndex;
            }

            if (TxtStyleFoundCount != null)
            {
                TxtStyleFoundCount.Text = customStyles.Count > 0
                    ? $"({customStyles.Count} custom style file{(customStyles.Count == 1 ? "" : "s")} found)"
                    : "(Default style active)";
            }

            // 2. Layers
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

            RebuildBothLists();
            UpdateTheme();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[PmTilesSettingsControl] RefreshView error: {ex.Message}");
        }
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
            Debug.WriteLine($"[PmTilesSettingsControl] RebuildBothLists error: {ex.Message}");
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
            Debug.WriteLine($"[PmTilesSettingsControl] RebuildSelectedLayersList error: {ex.Message}");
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
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 2, 0, 4)
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // Drag handle + checkbox
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // 1. Drag Handle + Enable Checkbox
        var leftPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };

        var dragHandle = new TextBlock
        {
            Text = "⋮⋮",
            FontSize = 13,
            FontWeight = FontWeights.Bold,
            Foreground = tm.TextMuted,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
            Cursor = Cursors.Hand
        };
        ToolTipService.SetToolTip(dragHandle, "Drag row to reorder layers");
        leftPanel.Children.Add(dragHandle);

        var chk = new CheckBox
        {
            IsChecked = layer.IsEnabled,
            VerticalAlignment = VerticalAlignment.Center
        };
        chk.Checked += (_, _) => { layer.IsEnabled = true; PersistSelectedLayers(); };
        chk.Unchecked += (_, _) => { layer.IsEnabled = false; PersistSelectedLayers(); };
        leftPanel.Children.Add(chk);

        Grid.SetColumn(leftPanel, 0);
        grid.Children.Add(leftPanel);

        // 2. File Name & Size
        var namePanel = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center };
        var txtName = new TextBlock
        {
            Text = layer.FileName,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = tm.TextPrimary,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap
        };
        var txtSize = new TextBlock
        {
            Text = fileInfo != null
                ? (fileInfo.IsValidArchive
                    ? $"Size: {fileInfo.FormattedSize}"
                    : $"⚠️ {fileInfo.ArchiveFormatError} ({fileInfo.FormattedSize})")
                : "⚠️ File not found in directory",
            FontSize = 10,
            Foreground = (fileInfo == null || !fileInfo.IsValidArchive)
                ? new SolidColorBrush(Color.FromArgb(255, 239, 68, 68))
                : tm.TextSecondary,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap
        };
        namePanel.Children.Add(txtName);
        namePanel.Children.Add(txtSize);
        Grid.SetColumn(namePanel, 1);
        grid.Children.Add(namePanel);

        // 3. Opacity Selector Button
        var btnOpacity = new Button
        {
            Content = $"{(int)(layer.Opacity * 100)}%",
            Style = pillStyle,
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(4, 0, 6, 0),
            FontSize = 10,
            FontWeight = FontWeights.SemiBold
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
        Grid.SetColumn(btnOpacity, 2);
        grid.Children.Add(btnOpacity);

        // 4. Action Buttons: Up (▲), Down (▼), Remove (✕)
        var actionPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        var btnUp = new Button
        {
            Content = "▲",
            Style = pillStyle,
            Padding = new Thickness(5, 2, 5, 2),
            Margin = new Thickness(1, 0, 2, 0),
            FontSize = 9
        };
        ToolTipService.SetToolTip(btnUp, "Move layer up in drawing order (draws over lower layers)");
        btnUp.Click += (_, _) => MoveSelectedLayer(rowBorder, -1);

        var btnDown = new Button
        {
            Content = "▼",
            Style = pillStyle,
            Padding = new Thickness(5, 2, 5, 2),
            Margin = new Thickness(1, 0, 2, 0),
            FontSize = 9
        };
        ToolTipService.SetToolTip(btnDown, "Move layer down in drawing order (draws under higher layers)");
        btnDown.Click += (_, _) => MoveSelectedLayer(rowBorder, 1);

        var btnRemove = new Button
        {
            Content = "✕",
            Style = pillStyle,
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(3, 0, 0, 0),
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromArgb(255, 239, 68, 68))
        };
        ToolTipService.SetToolTip(btnRemove, "Remove layer from selected list");
        btnRemove.Click += (_, _) => RemoveSelectedLayer(layer, rowBorder);

        actionPanel.Children.Add(btnUp);
        actionPanel.Children.Add(btnDown);
        actionPanel.Children.Add(btnRemove);
        Grid.SetColumn(actionPanel, 3);
        grid.Children.Add(actionPanel);

        rowBorder.Child = grid;
        rowBorder.Tag = new LayerRowControls(btnUp, btnDown);
        rowBorder.Loaded += (_, _) => AttachRowDragAndDrop(rowBorder, chk, layer);
        return rowBorder;
    }

    private void AttachRowDragAndDrop(Border rowBorder, CheckBox chk, PmTileLayerConfig layer)
    {
        try
        {
            object? rowDom = Interop.GetDiv(rowBorder);
            object? panelDom = LayersListPanel != null ? Interop.GetDiv(LayersListPanel) : null;
            if (rowDom == null || panelDom == null)
            {
                Dispatcher.BeginInvoke(() => AttachRowDragAndDrop(rowBorder, chk, layer));
                return;
            }

            object? chkDom = Interop.GetDiv(chk);

            Action<string, string, bool> onDropReorder = (sourceFile, targetFile, insertAfter) =>
            {
                ReorderSelectedLayer(sourceFile, targetFile, insertAfter);
            };

            Interop.ExecuteJavaScriptVoid(@"
                (function(panelEl, rowEl, chkEl, fileName, onDropCb) {
                    if (!panelEl || !rowEl) return;
                    rowEl.dataset.pwLayerFile = fileName;
                    rowEl.setAttribute('draggable', 'true');
                    rowEl.style.cursor = 'grab';

                    if (rowEl.dataset.pwDragBound === '1') return;
                    rowEl.dataset.pwDragBound = '1';

                    rowEl.addEventListener('mousedown', function(e) {
                        var hitInteractive = false;
                        if (chkEl && e.target && chkEl.contains(e.target)) {
                            hitInteractive = true;
                        } else if (e.target && e.target.closest) {
                            hitInteractive = !!e.target.closest('button, input, label, select, textarea, a');
                        }
                        panelEl._pwSuppressDrag = hitInteractive;
                    }, true);

                    rowEl.addEventListener('dragstart', function(e) {
                        if (panelEl._pwSuppressDrag) {
                            e.preventDefault();
                            return;
                        }
                        var srcFile = rowEl.dataset.pwLayerFile;
                        if (!srcFile) return;
                        panelEl._pwDraggedFile = srcFile;
                        panelEl._pwDropCallback = onDropCb;
                        rowEl.style.opacity = '0.45';
                        if (e.dataTransfer) {
                            e.dataTransfer.effectAllowed = 'move';
                            try { e.dataTransfer.setData('text/plain', srcFile); } catch(err) {}
                        }
                    });

                    rowEl.addEventListener('dragover', function(e) {
                        if (!panelEl._pwDraggedFile || panelEl._pwDraggedFile === rowEl.dataset.pwLayerFile) return;
                        e.preventDefault();
                        if (e.dataTransfer) e.dataTransfer.dropEffect = 'move';

                        var children = panelEl.children;
                        for (var i = 0; i < children.length; i++) {
                            if (children[i] !== rowEl) {
                                children[i].style.boxShadow = '';
                            }
                        }

                        var rect = rowEl.getBoundingClientRect();
                        var insertAfter = (e.clientY - rect.top) > (rect.height / 2);
                        rowEl.style.boxShadow = insertAfter
                            ? 'inset 0 -3px 0 #38BDF8'
                            : 'inset 0 3px 0 #38BDF8';
                    });

                    rowEl.addEventListener('dragleave', function(e) {
                        if (!rowEl.contains(e.relatedTarget)) {
                            rowEl.style.boxShadow = '';
                        }
                    });

                    rowEl.addEventListener('drop', function(e) {
                        e.preventDefault();
                        var srcFile = panelEl._pwDraggedFile;
                        if (!srcFile && e.dataTransfer) {
                            try { srcFile = e.dataTransfer.getData('text/plain'); } catch(err) {}
                        }
                        var targetFile = rowEl.dataset.pwLayerFile;
                        var rect = rowEl.getBoundingClientRect();
                        var insertAfter = (e.clientY - rect.top) > (rect.height / 2);

                        var children = panelEl.children;
                        for (var i = 0; i < children.length; i++) {
                            children[i].style.opacity = '';
                            children[i].style.boxShadow = '';
                        }
                        panelEl._pwDraggedFile = null;
                        panelEl._pwSuppressDrag = false;

                        if (srcFile && targetFile && srcFile !== targetFile && panelEl._pwDropCallback) {
                            panelEl._pwDropCallback(srcFile, targetFile, !!insertAfter);
                        }
                    });

                    rowEl.addEventListener('dragend', function() {
                        panelEl._pwDraggedFile = null;
                        panelEl._pwSuppressDrag = false;
                        var children = panelEl.children;
                        for (var i = 0; i < children.length; i++) {
                            children[i].style.opacity = '';
                            children[i].style.boxShadow = '';
                        }
                    });
                })($0, $1, $2, $3, $4);
            ", panelDom, rowDom, chkDom, layer.FileName, onDropReorder);
        }
        catch { }
    }

    private void ReorderSelectedLayer(string sourceFileName, string targetFileName, bool insertAfter)
    {
        Dispatcher.BeginInvoke(() =>
        {
            int sourceIdx = _workingLayers.FindIndex(l =>
                string.Equals(l.FileName, sourceFileName, StringComparison.OrdinalIgnoreCase));
            int targetIdx = _workingLayers.FindIndex(l =>
                string.Equals(l.FileName, targetFileName, StringComparison.OrdinalIgnoreCase));

            if (sourceIdx < 0 || targetIdx < 0 || sourceIdx == targetIdx) return;

            var moving = _workingLayers[sourceIdx];
            _workingLayers.RemoveAt(sourceIdx);

            targetIdx = _workingLayers.FindIndex(l =>
                string.Equals(l.FileName, targetFileName, StringComparison.OrdinalIgnoreCase));
            if (targetIdx < 0) return;

            int insertIdx = insertAfter ? targetIdx + 1 : targetIdx;
            insertIdx = Math.Clamp(insertIdx, 0, _workingLayers.Count);
            _workingLayers.Insert(insertIdx, moving);

            PersistSelectedLayers();
            RebuildSelectedLayersList();
        });
    }

    private void MoveSelectedLayer(Border rowBorder, int direction)
    {
        if (LayersListPanel == null) return;
        var currentIndex = LayersListPanel.Children.IndexOf(rowBorder);
        if (currentIndex < 0) return;
        var targetIndex = currentIndex + direction;
        if (targetIndex < 0 || targetIndex >= _workingLayers.Count) return;

        var temp = _workingLayers[currentIndex];
        _workingLayers[currentIndex] = _workingLayers[targetIndex];
        _workingLayers[targetIndex] = temp;

        PersistSelectedLayers();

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
            Debug.WriteLine($"[PmTilesSettingsControl] PersistSelectedLayers error: {ex.Message}");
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
                    Padding = new Thickness(8, 6, 8, 6),
                    Margin = new Thickness(0, 2, 0, 4)
                };

                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                // File Name & Size
                var namePanel = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center };
                var txtName = new TextBlock
                {
                    Text = targetFile.FileName,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = tm.TextPrimary,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    TextWrapping = TextWrapping.NoWrap
                };
                var txtSize = new TextBlock
                {
                    Text = targetFile.IsValidArchive
                        ? $"Size: {targetFile.FormattedSize}"
                        : $"⚠️ {targetFile.ArchiveFormatError} ({targetFile.FormattedSize})",
                    FontSize = 10,
                    Foreground = !targetFile.IsValidArchive
                        ? new SolidColorBrush(Color.FromArgb(255, 239, 68, 68))
                        : tm.TextSecondary,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    TextWrapping = TextWrapping.NoWrap
                };
                namePanel.Children.Add(txtName);
                namePanel.Children.Add(txtSize);
                Grid.SetColumn(namePanel, 0);
                grid.Children.Add(namePanel);

                // Add Button
                var btnAdd = new Button
                {
                    Content = "➕ Add",
                    Style = pillStyle,
                    Padding = new Thickness(8, 4, 8, 4),
                    Margin = new Thickness(6, 0, 0, 0),
                    FontSize = 10,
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
            Debug.WriteLine($"[PmTilesSettingsControl] RebuildAvailableFilesList error: {ex.Message}");
        }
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

    private void BtnRefreshFiles_Click(object sender, RoutedEventArgs e)
    {
        PersistSelectedLayers();
        OfflineDataService.EnsureDirectoriesExist();
        OfflineDataService.ClearLayersCache();
        ShowWithLoading(forceRescan: true);
    }

    private void BtnSaveOnly_Click(object sender, RoutedEventArgs e)
    {
        SaveSettings();
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void BtnApplyAndUse_Click(object sender, RoutedEventArgs e)
    {
        SaveSettings();
        ApplyAndUseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void SaveSettings()
    {
        _isInternalUpdate = true;
        try
        {
            if (CmbStyleFile != null && CmbStyleFile.SelectedItem != null)
            {
                var sel = CmbStyleFile.SelectedItem.ToString() ?? string.Empty;
                if (sel.StartsWith("Default: ", StringComparison.OrdinalIgnoreCase))
                {
                    OfflineDataService.SelectedStyleFile = string.Empty;
                }
                else if (sel.Equals(NoStyleOptionName, StringComparison.OrdinalIgnoreCase))
                {
                    OfflineDataService.SelectedStyleFile = "none";
                }
                else
                {
                    OfflineDataService.SelectedStyleFile = sel;
                }
            }
        }
        finally
        {
            _isInternalUpdate = false;
        }

        PersistSelectedLayers();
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
        if (TxtSectionStyle != null) TxtSectionStyle.Foreground = tm.Accent;
        if (TxtSectionLayers != null) TxtSectionLayers.Foreground = tm.Accent;
        if (TxtSectionAvailable != null) TxtSectionAvailable.Foreground = tm.Accent;
        if (TxtStyleFoundCount != null) TxtStyleFoundCount.Foreground = tm.TextSecondary;
        if (TxtStyleInstructions != null) TxtStyleInstructions.Foreground = tm.TextSecondary;
        if (TxtLayerInstructions != null) TxtLayerInstructions.Foreground = tm.TextSecondary;
        if (TxtAvailableCount != null) TxtAvailableCount.Foreground = tm.TextSecondary;
        if (TxtAvailableInstructions != null) TxtAvailableInstructions.Foreground = tm.TextSecondary;
    }

    private void BtnClose_Click(object? sender, RoutedEventArgs e)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}
