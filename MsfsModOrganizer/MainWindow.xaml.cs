using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MsfsModOrganizer.Models;
using MsfsModOrganizer.ViewModels;
using Screen = System.Windows.Forms.Screen;

namespace MsfsModOrganizer;

/// <summary>
/// Unified single-window workspace for HangarSort (Install &amp; Sort, My Library + Community Linker,
/// Scenery World Explorer, Storage Breakdown, and Install History).
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private bool _suppressTreeMapFly;

    public MainWindow() : this(null)
    {
    }

    public MainWindow(MainViewModel? viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel ?? new MainViewModel();
        DataContext = _viewModel;

        double savedSplitter = Math.Clamp(_viewModel.Settings.ScenerySplitterWidth, 180, 720);
        AirportSelectorColumn.Width = new GridLength(savedSplitter);

        _viewModel.Library.LinksChanged += (_, _) => WorldMap.RefreshPinVisuals();
        _viewModel.Library.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(InstalledModsViewModel.StatsText) &&
                !string.IsNullOrWhiteSpace(_viewModel.Library.StatsText))
            {
                _viewModel.LatestActivityMessage = _viewModel.Library.StatsText;
            }
        };

        _viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainViewModel.LogOutput))
            {
                LogScroll.ScrollToEnd();
            }
        };

        SourceInitialized += MainWindow_SourceInitialized;
        Closing += MainWindow_Closing;
    }

    private void MainWindow_SourceInitialized(object? sender, EventArgs e)
    {
        ApplySafeWindowPlacement();
    }

    private void ApplySafeWindowPlacement()
    {
        var settings = _viewModel.Settings;

        double desiredWidth = settings.WindowWidth >= 900 ? settings.WindowWidth : 1320;
        double desiredHeight = settings.WindowHeight >= 600 ? settings.WindowHeight : 820;

        if (!string.IsNullOrEmpty(settings.WindowGeometry))
        {
            var parts = settings.WindowGeometry.Split('x');
            if (parts.Length == 2 &&
                double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double legacyW) &&
                double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double legacyH) &&
                legacyW >= 900 && legacyH >= 600)
            {
                desiredWidth = legacyW;
                desiredHeight = legacyH;
            }
        }

        Rect workArea = SystemParameters.WorkArea;
        try
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
            double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

            double refLeft = settings.WindowLeft ?? Left;
            double refTop = settings.WindowTop ?? Top;
            var pixelRect = new System.Drawing.Rectangle(
                (int)(refLeft * scaleX),
                (int)(refTop * scaleY),
                (int)(desiredWidth * scaleX),
                (int)(desiredHeight * scaleY));

            var screen = Screen.FromRectangle(pixelRect);
            workArea = new Rect(
                screen.WorkingArea.Left / scaleX,
                screen.WorkingArea.Top / scaleY,
                screen.WorkingArea.Width / scaleX,
                screen.WorkingArea.Height / scaleY);
        }
        catch { }

        Width = Math.Min(desiredWidth, Math.Max(MinWidth, workArea.Width * 0.96));
        Height = Math.Min(desiredHeight, Math.Max(MinHeight, workArea.Height * 0.96));

        if (settings.WindowLeft.HasValue && settings.WindowTop.HasValue)
        {
            Left = Math.Clamp(settings.WindowLeft.Value, workArea.Left, Math.Max(workArea.Left, workArea.Right - Width));
            Top = Math.Clamp(settings.WindowTop.Value, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - Height));
        }
        else
        {
            Left = workArea.Left + Math.Max(0, (workArea.Width - Width) / 2.0);
            Top = workArea.Top + Math.Max(0, (workArea.Height - Height) / 2.0);
        }

        if (settings.WindowMaximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        var settings = _viewModel.Settings;
        settings.WindowMaximized = WindowState == WindowState.Maximized;

        Rect bounds = WindowState == WindowState.Normal
            ? new Rect(Left, Top, ActualWidth, ActualHeight)
            : RestoreBounds;

        if (bounds.Width >= 900 && bounds.Height >= 600)
        {
            settings.WindowLeft = bounds.Left;
            settings.WindowTop = bounds.Top;
            settings.WindowWidth = bounds.Width;
            settings.WindowHeight = bounds.Height;
            settings.WindowGeometry = string.Create(
                CultureInfo.InvariantCulture,
                $"{bounds.Width:0}x{bounds.Height:0}");
        }

        if (AirportSelectorColumn.Width.IsAbsolute && AirportSelectorColumn.Width.Value >= 180)
        {
            settings.ScenerySplitterWidth = Math.Clamp(AirportSelectorColumn.Width.Value, 180, 720);
        }

        _viewModel.SaveSettings();
    }

    // ==================== INSTALL & SORT GRID ====================
    private void ModsDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _viewModel.UpdateSelectedMods(ModsDataGrid.SelectedItems);
    }

    private void ModsDataGrid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        PreserveMultiSelectOnRightClick(ModsDataGrid, e);
    }

    // ==================== MY LIBRARY & STORAGE GRIDS ====================
    private void InstalledGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _viewModel.Library.UpdateSelection(InstalledGrid.SelectedItems);
    }

    private void InstalledGrid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        PreserveMultiSelectOnRightClick(InstalledGrid, e);
    }

    private void LargestModsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _viewModel.Library.UpdateSelection(LargestModsGrid.SelectedItems);
    }

    private void LibraryToolsButton_Click(object sender, RoutedEventArgs e)
    {
        if (LibraryToolsButton.ContextMenu != null)
        {
            LibraryToolsButton.ContextMenu.PlacementTarget = LibraryToolsButton;
            LibraryToolsButton.ContextMenu.IsOpen = true;
        }
    }

    private static void PreserveMultiSelectOnRightClick(DataGrid grid, MouseButtonEventArgs e)
    {
        var dep = e.OriginalSource as DependencyObject;
        while (dep != null && dep is not DataGridRow)
        {
            dep = VisualTreeHelper.GetParent(dep);
        }

        if (dep is DataGridRow row && row.IsSelected && grid.SelectedItems.Count > 1)
        {
            row.Focus();
            e.Handled = true;
        }
    }

    // ==================== SCENERY WORLD EXPLORER ====================
    private void SceneryTreeView_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var dep = e.OriginalSource as DependencyObject;
        while (dep != null && dep is not TreeViewItem)
        {
            dep = VisualTreeHelper.GetParent(dep);
        }

        if (dep is TreeViewItem tvi)
        {
            tvi.IsSelected = true;
            tvi.Focus();
        }
    }

    private void SceneryTreeView_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is SceneryTreeNode { Mod: not null } modNode)
        {
            _viewModel.Library.UpdateSelection(new[] { modNode.Mod });
        }
        else
        {
            _viewModel.Library.UpdateSelection(null);
        }

        if (!_suppressTreeMapFly && e.NewValue is SceneryTreeNode { Latitude: not null, Longitude: not null } node)
        {
            WorldMap.FocusOnLatLon(node.Latitude.Value, node.Longitude.Value, targetZoom: 12.5);
        }
    }

    private void SceneryTreeView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (SceneryTreeView.SelectedItem is SceneryTreeNode { Mod: not null } node)
        {
            _viewModel.Library.OpenFolder(node.Mod);
            e.Handled = true;
        }
    }

    private void WorldMap_ModPinClicked(object? sender, Mod mod)
    {
        SelectModInSceneryTree(mod);
    }

    public bool SelectModInSceneryTree(Mod targetMod)
    {
        var path = new List<SceneryTreeNode>();
        if (!TryFindModNodePath(_viewModel.Library.SceneryTree, targetMod, path) || path.Count == 0)
        {
            return false;
        }

        _suppressTreeMapFly = true;
        try
        {
            ClearTreeSelection(_viewModel.Library.SceneryTree);

            for (int i = 0; i < path.Count - 1; i++)
            {
                path[i].IsExpanded = true;
            }

            var leafNode = path[^1];
            leafNode.IsSelected = true;
            if (leafNode.Mod != null)
            {
                _viewModel.Library.UpdateSelection(new[] { leafNode.Mod });
            }

            SceneryTreeView.UpdateLayout();

            ItemsControl parentControl = SceneryTreeView;
            TreeViewItem? targetContainer = null;

            for (int i = 0; i < path.Count; i++)
            {
                parentControl.ApplyTemplate();
                parentControl.UpdateLayout();

                targetContainer = parentControl.ItemContainerGenerator.ContainerFromItem(path[i]) as TreeViewItem;
                if (targetContainer == null)
                {
                    break;
                }

                if (i < path.Count - 1)
                {
                    targetContainer.IsExpanded = true;
                    targetContainer.ApplyTemplate();
                    var itemsPresenter = FindVisualChild<ItemsPresenter>(targetContainer);
                    if (itemsPresenter != null && itemsPresenter.Visibility != Visibility.Visible)
                    {
                        itemsPresenter.SetCurrentValue(VisibilityProperty, Visibility.Visible);
                    }
                    targetContainer.UpdateLayout();
                    parentControl = targetContainer;
                }
            }

            if (targetContainer != null)
            {
                targetContainer.IsSelected = true;
                targetContainer.Focus();
                targetContainer.BringIntoView();
            }

            return true;
        }
        finally
        {
            _suppressTreeMapFly = false;
        }
    }

    private static void ClearTreeSelection(IEnumerable<SceneryTreeNode> nodes)
    {
        foreach (var node in nodes)
        {
            if (node.IsSelected) node.IsSelected = false;
            if (node.Children.Count > 0) ClearTreeSelection(node.Children);
        }
    }

    private static bool TryFindModNodePath(
        IEnumerable<SceneryTreeNode> nodes,
        Mod targetMod,
        List<SceneryTreeNode> currentPath)
    {
        foreach (var node in nodes)
        {
            currentPath.Add(node);

            if (node.Mod != null &&
                (ReferenceEquals(node.Mod, targetMod) ||
                 (!string.IsNullOrEmpty(node.Mod.Path) &&
                  string.Equals(node.Mod.Path, targetMod.Path, StringComparison.OrdinalIgnoreCase))))
            {
                return true;
            }

            if (node.Children.Count > 0 && TryFindModNodePath(node.Children, targetMod, currentPath))
            {
                return true;
            }

            currentPath.RemoveAt(currentPath.Count - 1);
        }

        return false;
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            var nested = FindVisualChild<T>(child);
            if (nested != null) return nested;
        }
        return null;
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => WorldMap.ZoomByFactor(1.0);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => WorldMap.ZoomByFactor(-1.0);
    private void ResetMap_Click(object sender, RoutedEventArgs e) => WorldMap.ResetView();

    // ==================== DRAG & DROP ====================
    private void Window_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)
            ? System.Windows.DragDropEffects.Copy
            : System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private async void Window_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) &&
            e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] droppedPaths &&
            droppedPaths.Length > 0)
        {
            _viewModel.NavigateSection("Install");
            await _viewModel.HandleDroppedPathsAsync(droppedPaths);
        }
    }
}
