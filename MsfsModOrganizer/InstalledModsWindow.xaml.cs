using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MsfsModOrganizer.Models;
using MsfsModOrganizer.ViewModels;

namespace MsfsModOrganizer
{
    public partial class InstalledModsWindow : Window
    {
        private readonly InstalledModsViewModel _viewModel;
        private bool _suppressTreeMapFly;

        public InstalledModsWindow(InstalledModsViewModel viewModel)
        {
            InitializeComponent();
            _viewModel = viewModel;
            DataContext = viewModel;
            _viewModel.LinksChanged += (_, _) => WorldMap.RefreshPinVisuals();

            if (_viewModel.Settings != null)
            {
                double savedSplitter = Math.Clamp(_viewModel.Settings.Current.ScenerySplitterWidth, 180, 720);
                AirportSelectorColumn.Width = new GridLength(savedSplitter);
            }

            SourceInitialized += InstalledModsWindow_SourceInitialized;
            Closing += InstalledModsWindow_Closing;
        }

        private void InstalledModsWindow_SourceInitialized(object? sender, EventArgs e)
        {
            var settings = _viewModel.Settings?.Current;
            if (settings == null) return;

            Rect workArea = SystemParameters.WorkArea;
            try
            {
                var dpi = VisualTreeHelper.GetDpi(this);
                double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
                double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
                double refLeft = settings.InstalledWindowLeft ?? Left;
                double refTop = settings.InstalledWindowTop ?? Top;
                var screen = System.Windows.Forms.Screen.FromRectangle(new System.Drawing.Rectangle(
                    (int)(refLeft * scaleX),
                    (int)(refTop * scaleY),
                    (int)(settings.InstalledWindowWidth * scaleX),
                    (int)(settings.InstalledWindowHeight * scaleY)));
                workArea = new Rect(
                    screen.WorkingArea.Left / scaleX,
                    screen.WorkingArea.Top / scaleY,
                    screen.WorkingArea.Width / scaleX,
                    screen.WorkingArea.Height / scaleY);
            }
            catch { }

            double desiredW = settings.InstalledWindowWidth >= MinWidth ? settings.InstalledWindowWidth : 1240;
            double desiredH = settings.InstalledWindowHeight >= MinHeight ? settings.InstalledWindowHeight : 780;
            Width = Math.Min(desiredW, Math.Max(MinWidth, workArea.Width * 0.96));
            Height = Math.Min(desiredH, Math.Max(MinHeight, workArea.Height * 0.96));

            if (settings.InstalledWindowLeft.HasValue && settings.InstalledWindowTop.HasValue)
            {
                Left = Math.Clamp(settings.InstalledWindowLeft.Value, workArea.Left, Math.Max(workArea.Left, workArea.Right - Width));
                Top = Math.Clamp(settings.InstalledWindowTop.Value, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - Height));
            }

            if (settings.InstalledWindowMaximized)
            {
                WindowState = WindowState.Maximized;
            }
        }

        private void InstalledModsWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_viewModel.Settings == null) return;

            var s = _viewModel.Settings.Current;
            s.InstalledWindowMaximized = WindowState == WindowState.Maximized;

            Rect bounds = WindowState == WindowState.Normal
                ? new Rect(Left, Top, ActualWidth, ActualHeight)
                : RestoreBounds;

            if (bounds.Width >= MinWidth && bounds.Height >= MinHeight)
            {
                s.InstalledWindowLeft = bounds.Left;
                s.InstalledWindowTop = bounds.Top;
                s.InstalledWindowWidth = bounds.Width;
                s.InstalledWindowHeight = bounds.Height;
            }

            if (AirportSelectorColumn.Width.IsAbsolute && AirportSelectorColumn.Width.Value >= 180)
            {
                s.ScenerySplitterWidth = Math.Clamp(AirportSelectorColumn.Width.Value, 180, 720);
            }

            _viewModel.Settings.Save();
        }

        private void InstalledGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _viewModel.UpdateSelection(InstalledGrid.SelectedItems);
        }

        private void LargestModsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _viewModel.UpdateSelection(LargestModsGrid.SelectedItems);
        }

        private void InstalledGrid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            var dep = e.OriginalSource as DependencyObject;
            while (dep != null && dep is not DataGridRow)
            {
                dep = VisualTreeHelper.GetParent(dep);
            }

            if (dep is DataGridRow row && row.IsSelected && InstalledGrid.SelectedItems.Count > 1)
            {
                row.Focus();
                e.Handled = true;
            }
        }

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
                _viewModel.UpdateSelection(new[] { modNode.Mod });
            }
            else
            {
                _viewModel.UpdateSelection(null);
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
                _viewModel.OpenFolder(node.Mod);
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
            if (!TryFindModNodePath(_viewModel.SceneryTree, targetMod, path) || path.Count == 0)
            {
                return false;
            }

            _suppressTreeMapFly = true;
            try
            {
                ClearTreeSelection(_viewModel.SceneryTree);

                for (int i = 0; i < path.Count - 1; i++)
                {
                    path[i].IsExpanded = true;
                }

                var leafNode = path[^1];
                leafNode.IsSelected = true;
                if (leafNode.Mod != null)
                {
                    _viewModel.UpdateSelection(new[] { leafNode.Mod });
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

        private void ZoomIn_Click(object sender, RoutedEventArgs e)
        {
            WorldMap.ZoomByFactor(1.0);
        }

        private void ZoomOut_Click(object sender, RoutedEventArgs e)
        {
            WorldMap.ZoomByFactor(-1.0);
        }

        private void ResetMap_Click(object sender, RoutedEventArgs e)
        {
            WorldMap.ResetView();
        }
    }
}
