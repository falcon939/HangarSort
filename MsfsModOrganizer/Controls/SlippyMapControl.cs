using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using MsfsModOrganizer.Models;
using MsfsModOrganizer.ViewModels;
using Path = System.IO.Path;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfButton = System.Windows.Controls.Button;
using WpfColor = System.Windows.Media.Color;
using WpfContextMenu = System.Windows.Controls.ContextMenu;
using WpfCursors = System.Windows.Input.Cursors;
using WpfImage = System.Windows.Controls.Image;
using WpfMenuItem = System.Windows.Controls.MenuItem;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfPoint = System.Windows.Point;
using WpfToolTip = System.Windows.Controls.ToolTip;

namespace MsfsModOrganizer.Controls
{
    /// <summary>
    /// Native WPF Web-Mercator Slippy Map supporting 100% free, API-key-free OpenStreetMap (Dark Aviation &amp; Standard)
    /// and Esri World Topographic tiles up to zoom 16 (runway/taxiway detail), with multi-addon airport pins and lazy screenshot hover cards.
    /// </summary>
    public class SlippyMapControl : Grid
    {
        public const double MinZoomLevel = 2.0;
        public const double MaxZoomLevel = 16.0;
        private const int MaxMemoryTiles = 450;

        private static readonly HttpClient TileHttpClient = CreateHttpClient();
        private static readonly SemaphoreSlim DownloadLimiter = new(6, 6);
        private static readonly SafeThumbnailConverter ThumbnailConverter = new();

        private static readonly Dictionary<string, BitmapSource> MemoryTileCache = new();
        private static readonly LinkedList<string> MemoryTileLru = new();
        private static readonly ConcurrentDictionary<string, byte> InFlightDownloads = new();
        private static readonly object CacheLock = new();

        private static readonly string DiskTileCacheRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".msfs_mod_organizer", "map_tiles");

        private readonly Canvas _tileCanvas;
        private readonly Canvas _pinCanvas;
        private readonly TextBlock _attributionText;
        private readonly Dictionary<string, WpfImage> _activeTileImages = new();
        private bool _pinRebuildQueued;
        private bool _pinsDirty = true;

        private double _centerNormX = 0.52;
        private double _centerNormY = 0.36;

        private bool _isPanning;
        private WpfPoint _panStartMouse;
        private double _panStartNormX;
        private double _panStartNormY;

        public static readonly DependencyProperty ItemsSourceProperty =
            DependencyProperty.Register(
                nameof(ItemsSource),
                typeof(IEnumerable),
                typeof(SlippyMapControl),
                new PropertyMetadata(null, OnItemsSourceChanged));

        public static readonly DependencyProperty ZoomLevelProperty =
            DependencyProperty.Register(
                nameof(ZoomLevel),
                typeof(double),
                typeof(SlippyMapControl),
                new FrameworkPropertyMetadata(2.4, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnZoomOrProviderChanged));

        public static readonly DependencyProperty MapProviderProperty =
            DependencyProperty.Register(
                nameof(MapProvider),
                typeof(string),
                typeof(SlippyMapControl),
                new PropertyMetadata("OsmDark", OnZoomOrProviderChanged));

        public static readonly DependencyProperty PinCommandProperty =
            DependencyProperty.Register(
                nameof(PinCommand),
                typeof(ICommand),
                typeof(SlippyMapControl),
                new PropertyMetadata(null));

        public IEnumerable? ItemsSource
        {
            get => (IEnumerable?)GetValue(ItemsSourceProperty);
            set => SetValue(ItemsSourceProperty, value);
        }

        public double ZoomLevel
        {
            get => (double)GetValue(ZoomLevelProperty);
            set => SetValue(ZoomLevelProperty, Math.Clamp(value, MinZoomLevel, MaxZoomLevel));
        }

        public string MapProvider
        {
            get => (string)GetValue(MapProviderProperty);
            set => SetValue(MapProviderProperty, value);
        }

        public ICommand? PinCommand
        {
            get => (ICommand?)GetValue(PinCommandProperty);
            set => SetValue(PinCommandProperty, value);
        }

        public event EventHandler<Mod>? ModPinClicked;

        public void RaiseModPinClicked(Mod? mod)
        {
            if (mod == null) return;
            ModPinClicked?.Invoke(this, mod);
            if (PinCommand?.CanExecute(mod) == true)
            {
                PinCommand.Execute(mod);
            }
        }

        public SlippyMapControl()
        {
            ClipToBounds = true;
            Background = new SolidColorBrush(WpfColor.FromRgb(14, 25, 45));
            Cursor = WpfCursors.SizeAll;

            _tileCanvas = new Canvas { IsHitTestVisible = false };
            _pinCanvas = new Canvas();

            _attributionText = new TextBlock
            {
                Text = "© OpenStreetMap contributors",
                FontSize = 10,
                Foreground = new SolidColorBrush(WpfColor.FromRgb(148, 163, 184))
            };

            var attribution = new Border
            {
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Background = new SolidColorBrush(WpfColor.FromArgb(185, 15, 23, 42)),
                CornerRadius = new CornerRadius(4, 0, 0, 0),
                Padding = new Thickness(8, 3, 8, 3),
                IsHitTestVisible = false,
                Child = _attributionText
            };

            Children.Add(_tileCanvas);
            Children.Add(_pinCanvas);
            Children.Add(attribution);

            SizeChanged += (_, _) => RedrawAll();
            Loaded += (_, _) => RedrawAll();
            IsVisibleChanged += (_, _) =>
            {
                if (IsVisible)
                {
                    if (_pinsDirty) RebuildPinsImmediate();
                    RedrawAll();
                }
            };
        }

        private static HttpClient CreateHttpClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("HangarSort/1.5 (Windows Desktop MSFS Addon Organizer)");
            return client;
        }

        private static void OnItemsSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is SlippyMapControl map)
            {
                if (e.OldValue is System.Collections.Specialized.INotifyCollectionChanged oldIncc)
                    oldIncc.CollectionChanged -= map.OnPinsCollectionChanged;
                if (e.NewValue is System.Collections.Specialized.INotifyCollectionChanged newIncc)
                    newIncc.CollectionChanged += map.OnPinsCollectionChanged;

                map.ScheduleRebuildPins();
            }
        }

        private void OnPinsCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            ScheduleRebuildPins();
        }

        private void ScheduleRebuildPins()
        {
            _pinsDirty = true;
            if (!IsVisible || _pinRebuildQueued) return;

            _pinRebuildQueued = true;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
            {
                _pinRebuildQueued = false;
                if (IsVisible && _pinsDirty)
                {
                    RebuildPinsImmediate();
                }
            }));
        }

        private static void OnZoomOrProviderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is SlippyMapControl map)
            {
                if (e.Property == MapProviderProperty)
                {
                    map._tileCanvas.Children.Clear();
                    map._activeTileImages.Clear();
                    map._attributionText.Text = map.MapProvider == "EsriTopo"
                        ? "Tiles © Esri & Contributors"
                        : "© OpenStreetMap contributors";
                }
                map.RedrawAll();
            }
        }

        public static (double NormX, double NormY) LatLonToMercator(double lat, double lon)
        {
            double clampedLat = Math.Clamp(lat, -85.05112878, 85.05112878);
            double normX = ((lon + 180.0) / 360.0) % 1.0;
            if (normX < 0) normX += 1.0;

            double rad = clampedLat * Math.PI / 180.0;
            double sin = Math.Sin(rad);
            double normY = 0.5 - Math.Log((1.0 + sin) / (1.0 - sin)) / (4.0 * Math.PI);
            return (normX, Math.Clamp(normY, 0.0, 1.0));
        }

        public void FocusOnLatLon(double lat, double lon, double targetZoom = 12.5)
        {
            var (nx, ny) = LatLonToMercator(lat, lon);
            _centerNormX = nx;
            _centerNormY = ClampCenterY(ny, targetZoom);
            ZoomLevel = Math.Clamp(targetZoom, MinZoomLevel, MaxZoomLevel);
            RedrawAll();
        }

        public void ResetView()
        {
            _centerNormX = 0.52;
            _centerNormY = 0.36;
            ZoomLevel = 2.4;
            RedrawAll();
        }

        public void ZoomByFactor(double deltaZoom, WpfPoint? anchorPoint = null)
        {
            double oldZoom = ZoomLevel;
            double newZoom = Math.Clamp(oldZoom + deltaZoom, MinZoomLevel, MaxZoomLevel);
            if (Math.Abs(newZoom - oldZoom) < 0.001) return;

            if (ActualWidth > 0 && ActualHeight > 0 && anchorPoint.HasValue)
            {
                double oldWorldSize = 256.0 * Math.Pow(2.0, oldZoom);
                double anchorNormX = _centerNormX + (anchorPoint.Value.X - ActualWidth / 2.0) / oldWorldSize;
                double anchorNormY = _centerNormY + (anchorPoint.Value.Y - ActualHeight / 2.0) / oldWorldSize;

                double newWorldSize = 256.0 * Math.Pow(2.0, newZoom);
                _centerNormX = NormalizeWrapX(anchorNormX - (anchorPoint.Value.X - ActualWidth / 2.0) / newWorldSize);
                _centerNormY = ClampCenterY(anchorNormY - (anchorPoint.Value.Y - ActualHeight / 2.0) / newWorldSize, newZoom);
            }

            ZoomLevel = newZoom;
            RedrawAll();
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            double step = e.Delta > 0 ? 0.55 : -0.55;
            ZoomByFactor(step, e.GetPosition(this));
            e.Handled = true;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);

            if (e.OriginalSource is DependencyObject dep)
            {
                var cur = dep;
                while (cur != null && cur != this)
                {
                    if (cur is WpfButton) return;
                    cur = VisualTreeHelper.GetParent(cur);
                }
            }

            _isPanning = true;
            _panStartMouse = e.GetPosition(this);
            _panStartNormX = _centerNormX;
            _panStartNormY = _centerNormY;
            CaptureMouse();
            e.Handled = true;
        }

        protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_isPanning || ActualWidth <= 0 || ActualHeight <= 0) return;

            var pos = e.GetPosition(this);
            double worldSize = 256.0 * Math.Pow(2.0, ZoomLevel);
            double dx = pos.X - _panStartMouse.X;
            double dy = pos.Y - _panStartMouse.Y;

            _centerNormX = NormalizeWrapX(_panStartNormX - dx / worldSize);
            _centerNormY = ClampCenterY(_panStartNormY - dy / worldSize, ZoomLevel);
            RedrawAll();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (_isPanning)
            {
                _isPanning = false;
                ReleaseMouseCapture();
                e.Handled = true;
            }
        }

        private static double NormalizeWrapX(double normX)
        {
            normX %= 1.0;
            if (normX < 0) normX += 1.0;
            return normX;
        }

        private double ClampCenterY(double normY, double zoom)
        {
            if (ActualHeight <= 0) return Math.Clamp(normY, 0.08, 0.92);
            double worldSize = 256.0 * Math.Pow(2.0, zoom);
            double halfViewNorm = Math.Min(0.45, (ActualHeight / 2.0) / worldSize);
            return Math.Clamp(normY, halfViewNorm, 1.0 - halfViewNorm);
        }

        private void RedrawAll()
        {
            if (!IsVisible || ActualWidth <= 2 || ActualHeight <= 2) return;
            if (_pinsDirty) RebuildPinsImmediate();
            RenderVisibleTiles();
            UpdatePinPositions();
        }

        private void RenderVisibleTiles()
        {
            if (!IsLoaded) return;

            double zoom = Math.Clamp(ZoomLevel, MinZoomLevel, MaxZoomLevel);
            int tileZ = Math.Clamp((int)Math.Floor(zoom), 2, 16);
            int n = 1 << tileZ;

            double worldSize = 256.0 * Math.Pow(2.0, zoom);
            double tileScreenSize = worldSize / n;

            double leftNorm = _centerNormX - (ActualWidth / 2.0) / worldSize;
            double rightNorm = _centerNormX + (ActualWidth / 2.0) / worldSize;
            double topNorm = Math.Max(0.0, _centerNormY - (ActualHeight / 2.0) / worldSize);
            double bottomNorm = Math.Min(1.0, _centerNormY + (ActualHeight / 2.0) / worldSize);

            int minTx = (int)Math.Floor(leftNorm * n);
            int maxTx = (int)Math.Floor(rightNorm * n);
            int minTy = Math.Clamp((int)Math.Floor(topNorm * n), 0, n - 1);
            int maxTy = Math.Clamp((int)Math.Floor(bottomNorm * n), 0, n - 1);

            string provider = string.IsNullOrWhiteSpace(MapProvider) ? "OsmDark" : MapProvider;
            var neededKeys = new HashSet<string>();

            for (int tx = minTx; tx <= maxTx; tx++)
            {
                int wrappedX = ((tx % n) + n) % n;
                double screenX = (ActualWidth / 2.0) + (((double)tx / n) - _centerNormX) * worldSize;

                for (int ty = minTy; ty <= maxTy; ty++)
                {
                    double screenY = (ActualHeight / 2.0) + (((double)ty / n) - _centerNormY) * worldSize;
                    string instanceKey = $"{provider}:{tileZ}:{tx}:{ty}";
                    neededKeys.Add(instanceKey);

                    if (!_activeTileImages.TryGetValue(instanceKey, out var img))
                    {
                        img = new WpfImage
                        {
                            Stretch = Stretch.Fill,
                            SnapsToDevicePixels = true
                        };
                        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.Linear);
                        _activeTileImages[instanceKey] = img;
                        _tileCanvas.Children.Add(img);
                    }

                    img.Width = tileScreenSize + 0.6;
                    img.Height = tileScreenSize + 0.6;
                    Canvas.SetLeft(img, screenX);
                    Canvas.SetTop(img, screenY);

                    string cacheKey = $"{provider}:{tileZ}:{wrappedX}:{ty}";
                    var bmp = TryGetMemoryTile(cacheKey);
                    if (bmp != null)
                    {
                        if (!ReferenceEquals(img.Source, bmp))
                            img.Source = bmp;
                    }
                    else
                    {
                        if (img.Source == null && tileZ > 2)
                        {
                            var parentKey = $"{provider}:{tileZ - 1}:{wrappedX / 2}:{ty / 2}";
                            var parentBmp = TryGetMemoryTile(parentKey);
                            if (parentBmp != null && parentBmp.PixelWidth >= 256 && parentBmp.PixelHeight >= 256)
                            {
                                int subX = (wrappedX % 2) * 128;
                                int subY = (ty % 2) * 128;
                                img.Source = new CroppedBitmap(parentBmp, new Int32Rect(subX, subY, 128, 128));
                            }
                        }

                        _ = EnsureTileLoadedAsync(provider, tileZ, wrappedX, ty, cacheKey);
                    }
                }
            }

            var staleKeys = _activeTileImages.Keys.Where(k => !neededKeys.Contains(k)).ToList();
            foreach (var stale in staleKeys)
            {
                if (_activeTileImages.Remove(stale, out var oldImg))
                {
                    _tileCanvas.Children.Remove(oldImg);
                }
            }
        }

        public void RefreshPinVisuals()
        {
            _pinsDirty = true;
            if (IsVisible)
            {
                RebuildPinsImmediate();
            }
        }

        private void RebuildPinsImmediate()
        {
            _pinsDirty = false;
            _pinCanvas.Children.Clear();
            if (ItemsSource == null) return;

            foreach (var item in ItemsSource)
            {
                if (item is not MapAirportPin pin) continue;
                var element = CreatePinElement(pin);
                _pinCanvas.Children.Add(element);
            }

            UpdatePinPositions();
        }

        private void UpdatePinPositions()
        {
            if (ActualWidth <= 2 || ActualHeight <= 2) return;

            double worldSize = 256.0 * Math.Pow(2.0, ZoomLevel);
            bool showLabels = ZoomLevel >= 6.2;

            foreach (UIElement child in _pinCanvas.Children)
            {
                if (child is not FrameworkElement { Tag: MapAirportPin pin } fe) continue;

                var (nx, ny) = LatLonToMercator(pin.Latitude, pin.Longitude);

                double dxNorm = nx - _centerNormX;
                if (dxNorm > 0.5) dxNorm -= 1.0;
                else if (dxNorm < -0.5) dxNorm += 1.0;

                double screenX = (ActualWidth / 2.0) + dxNorm * worldSize;
                double screenY = (ActualHeight / 2.0) + (ny - _centerNormY) * worldSize;

                if (screenX < -100 || screenX > ActualWidth + 100 || screenY < -40 || screenY > ActualHeight + 40)
                {
                    fe.Visibility = Visibility.Collapsed;
                    continue;
                }

                fe.Visibility = Visibility.Visible;
                if (fe is StackPanel sp && sp.Children.Count > 1)
                {
                    sp.Children[1].Visibility = showLabels ? Visibility.Visible : Visibility.Collapsed;
                }

                double halfPin = pin.IsMultiMod ? 9.5 : 6.0;
                Canvas.SetLeft(fe, screenX - halfPin);
                Canvas.SetTop(fe, screenY - halfPin);
            }
        }

        private FrameworkElement CreatePinElement(MapAirportPin pin)
        {
            bool mutedUnlinked = pin.UseLinkerTint && !pin.AnyLinked && !pin.HasConflict;

            var fillColor = pin.HasConflict
                ? WpfColor.FromRgb(239, 68, 68)    // Coral Red when an unignored airport conflict exists
                : (mutedUnlinked
                    ? WpfColor.FromRgb(71, 85, 105) // Muted slate when unlinked in Community
                    : (pin.UseLinkerTint && pin.AnyLinked
                        ? WpfColor.FromRgb(16, 185, 129) // Emerald green when actively linked in Community
                        : (pin.IsMultiMod
                            ? WpfColor.FromRgb(14, 165, 233)
                            : WpfColor.FromRgb(59, 130, 246))));

            UIElement pinVisual;
            double btnSize;

            if (pin.IsMultiMod)
            {
                btnSize = 19;
                pinVisual = new Border
                {
                    MinWidth = 19,
                    Height = 19,
                    Padding = new Thickness(4, 0, 4, 0),
                    CornerRadius = new CornerRadius(9.5),
                    Background = new SolidColorBrush(fillColor),
                    BorderBrush = WpfBrushes.White,
                    BorderThickness = new Thickness(1.6),
                    Child = new TextBlock
                    {
                        Text = pin.AddonCount.ToString(),
                        FontSize = 10,
                        FontWeight = FontWeights.Bold,
                        Foreground = WpfBrushes.White,
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
            }
            else
            {
                btnSize = 12;
                pinVisual = new Ellipse
                {
                    Width = 12,
                    Height = 12,
                    Fill = new SolidColorBrush(fillColor),
                    Stroke = WpfBrushes.White,
                    StrokeThickness = 1.6
                };
            }

            var btn = new WpfButton
            {
                MinWidth = btnSize,
                Height = btnSize,
                Padding = new Thickness(0),
                Cursor = WpfCursors.Hand,
                Background = WpfBrushes.Transparent,
                BorderThickness = new Thickness(0),
                Content = pinVisual
            };

            var template = new ControlTemplate(typeof(WpfButton));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            template.VisualTree = presenter;
            btn.Template = template;

            btn.Click += (_, e) =>
            {
                var leadMod = pin.Mod ?? pin.Mods.FirstOrDefault();
                RaiseModPinClicked(leadMod);

                bool hasDistinctTreeLocations = pin.IsMultiMod &&
                    pin.Mods.Select(m => m.PrimaryAirportCode ?? string.Empty)
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .Count() > 1;

                if (hasDistinctTreeLocations)
                {
                    OpenMultiModPickerMenu(btn, pin);
                }
                e.Handled = true;
            };

            btn.MouseRightButtonUp += (_, e) =>
            {
                if (pin.IsMultiMod && pin.Mods.Count > 1)
                {
                    OpenMultiModPickerMenu(btn, pin);
                    e.Handled = true;
                }
                else
                {
                    RaiseModPinClicked(pin.Mod ?? pin.Mods.FirstOrDefault());
                    e.Handled = true;
                }
            };

            ToolTipService.SetInitialShowDelay(btn, 100);
            ToolTipService.SetShowDuration(btn, 25000);
            var bareTooltipTemplate = new ControlTemplate(typeof(WpfToolTip))
            {
                VisualTree = new FrameworkElementFactory(typeof(ContentPresenter))
            };
            btn.ToolTip = new WpfToolTip
            {
                Background = WpfBrushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                HasDropShadow = false,
                Template = bareTooltipTemplate
            };
            btn.ToolTipOpening += (_, _) =>
            {
                if (btn.ToolTip is WpfToolTip tt && tt.Content == null)
                {
                    tt.Content = BuildPinToolTipCard(pin);
                }
            };

            var labelBadge = new Border
            {
                Background = new SolidColorBrush(WpfColor.FromArgb(210, 15, 23, 42)),
                BorderBrush = new SolidColorBrush(WpfColor.FromRgb(45, 60, 84)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(4, -2, 0, 0),
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
                Child = new TextBlock
                {
                    Text = pin.PinLabel,
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(WpfColor.FromRgb(241, 245, 249))
                }
            };

            var container = new StackPanel
            {
                Orientation = WpfOrientation.Horizontal,
                Tag = pin
            };
            container.Children.Add(btn);
            container.Children.Add(labelBadge);
            return container;
        }

        private void OpenMultiModPickerMenu(WpfButton anchorButton, MapAirportPin pin)
        {
            var menu = new WpfContextMenu();
            foreach (var mod in pin.Mods)
            {
                string tag = mod.IsConflict ? " [Conflict]" : (mod.IgnoreIcaoConflict ? " [Addon/Fix]" : "");
                var item = new WpfMenuItem
                {
                    Header = $"Show '{mod.Name}' (v{mod.PackageVersion}){tag}"
                };
                var capturedMod = mod;
                item.Click += (_, _) =>
                {
                    RaiseModPinClicked(capturedMod);
                };
                menu.Items.Add(item);
            }

            menu.PlacementTarget = anchorButton;
            menu.IsOpen = true;
        }

        private static UIElement BuildPinToolTipCard(MapAirportPin pin)
        {
            var stack = new StackPanel();

            if (string.IsNullOrWhiteSpace(pin.ThumbnailPath) && pin.Mod != null)
            {
                pin.Mod.EnsureThumbnailResolved();
                pin.ThumbnailPath = pin.Mod.ThumbnailPath;
            }

            if (pin.HasThumbnail)
            {
                var imgSrc = ThumbnailConverter.Convert(pin.ThumbnailPath, typeof(ImageSource), string.Empty, System.Globalization.CultureInfo.InvariantCulture) as ImageSource;
                if (imgSrc != null)
                {
                    stack.Children.Add(new Border
                    {
                        MaxWidth = 282,
                        MaxHeight = 172,
                        CornerRadius = new CornerRadius(6),
                        ClipToBounds = true,
                        Margin = new Thickness(0, 0, 0, 8),
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                        Background = new SolidColorBrush(WpfColor.FromRgb(15, 23, 42)),
                        Child = new WpfImage
                        {
                            Source = imgSrc,
                            Stretch = Stretch.Uniform,
                            MaxWidth = 282,
                            MaxHeight = 172
                        }
                    });
                }
            }

            var headerRow = new StackPanel { Orientation = WpfOrientation.Horizontal };
            headerRow.Children.Add(new Border
            {
                Background = new SolidColorBrush(WpfColor.FromRgb(30, 58, 95)),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 1, 6, 1),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = pin.Icao,
                    FontWeight = FontWeights.Bold,
                    FontSize = 11.5,
                    Foreground = new SolidColorBrush(WpfColor.FromRgb(96, 165, 250))
                }
            });
            headerRow.Children.Add(new TextBlock
            {
                Text = pin.AirportName,
                FontWeight = FontWeights.SemiBold,
                FontSize = 12.5,
                MaxWidth = 185,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(WpfColor.FromRgb(241, 245, 249))
            });
            stack.Children.Add(headerRow);

            var modsToList = pin.Mods.Count > 0 ? pin.Mods : (pin.Mod != null ? new List<Mod> { pin.Mod } : new List<Mod>());

            if (modsToList.Count > 1)
            {
                stack.Children.Add(new TextBlock
                {
                    Text = $"{modsToList.Count} addons at this airport (click pin to view in selector):",
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 6, 0, 2),
                    Foreground = new SolidColorBrush(WpfColor.FromRgb(96, 165, 250))
                });
            }

            foreach (var m in modsToList.Take(6))
            {
                string linkTag = pin.UseLinkerTint ? (m.IsLinked ? " • Linked" : " • Unlinked") : "";
                string statusSuffix = (m.IsConflict ? " • Conflict" : (m.IgnoreIcaoConflict ? " • Addon/Fix" : "")) + linkTag;
                var lineColor = m.IsConflict
                    ? WpfColor.FromRgb(248, 113, 113)
                    : WpfColor.FromRgb(203, 213, 225);

                stack.Children.Add(new TextBlock
                {
                    Text = modsToList.Count > 1 ? $"• {m.Name} (v{m.PackageVersion}){statusSuffix}" : m.Name,
                    FontSize = 11.5,
                    FontWeight = modsToList.Count > 1 ? FontWeights.Medium : FontWeights.Normal,
                    Margin = new Thickness(0, 3, 0, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = new SolidColorBrush(lineColor)
                });

                if (modsToList.Count == 1)
                {
                    var meta = string.IsNullOrWhiteSpace(m.Creator) ? $"v{m.PackageVersion}" : $"v{m.PackageVersion}  •  {m.Creator}";
                    stack.Children.Add(new TextBlock
                    {
                        Text = meta,
                        FontSize = 11,
                        Margin = new Thickness(0, 1, 0, 0),
                        Foreground = new SolidColorBrush(WpfColor.FromRgb(148, 163, 184))
                    });
                }
            }

            if (modsToList.Count > 6)
            {
                stack.Children.Add(new TextBlock
                {
                    Text = $"+ {modsToList.Count - 6} more...",
                    FontSize = 11,
                    Foreground = new SolidColorBrush(WpfColor.FromRgb(148, 163, 184))
                });
            }

            return new Border
            {
                Background = new SolidColorBrush(WpfColor.FromRgb(30, 41, 59)),
                BorderBrush = new SolidColorBrush(WpfColor.FromRgb(45, 60, 84)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10),
                Width = 304,
                Child = stack
            };
        }

        private static BitmapSource? TryGetMemoryTile(string cacheKey)
        {
            lock (CacheLock)
            {
                return MemoryTileCache.TryGetValue(cacheKey, out var bmp) ? bmp : null;
            }
        }

        private static void StoreMemoryTile(string cacheKey, BitmapSource bitmap)
        {
            lock (CacheLock)
            {
                if (MemoryTileCache.ContainsKey(cacheKey)) return;
                MemoryTileCache[cacheKey] = bitmap;
                MemoryTileLru.AddLast(cacheKey);
                while (MemoryTileLru.Count > MaxMemoryTiles)
                {
                    var oldest = MemoryTileLru.First!.Value;
                    MemoryTileLru.RemoveFirst();
                    MemoryTileCache.Remove(oldest);
                }
            }
        }

        private async Task EnsureTileLoadedAsync(string provider, int z, int x, int y, string cacheKey)
        {
            if (!InFlightDownloads.TryAdd(cacheKey, 1)) return;

            try
            {
                // OsmDark and OSM share the exact same raw OpenStreetMap disk cache!
                string diskFolder = provider == "EsriTopo" ? "esritopo" : "osm";
                string ext = provider == "EsriTopo" ? "jpg" : "png";
                var diskPath = Path.Combine(DiskTileCacheRoot, diskFolder, z.ToString(), $"{x}_{y}.{ext}");
                byte[]? bytes = null;

                if (File.Exists(diskPath))
                {
                    try { bytes = await File.ReadAllBytesAsync(diskPath).ConfigureAwait(false); } catch { }
                }

                if (bytes == null || bytes.Length == 0)
                {
                    await DownloadLimiter.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        string url = BuildTileUrl(provider, z, x, y);
                        bytes = await TileHttpClient.GetByteArrayAsync(url).ConfigureAwait(false);
                        var dir = Path.GetDirectoryName(diskPath);
                        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                        await File.WriteAllBytesAsync(diskPath, bytes).ConfigureAwait(false);
                    }
                    finally
                    {
                        DownloadLimiter.Release();
                    }
                }

                if (bytes != null && bytes.Length > 0)
                {
                    using var ms = new MemoryStream(bytes);
                    var rawBmp = new BitmapImage();
                    rawBmp.BeginInit();
                    rawBmp.CacheOption = BitmapCacheOption.OnLoad;
                    rawBmp.StreamSource = ms;
                    rawBmp.EndInit();
                    rawBmp.Freeze();

                    BitmapSource finalBmp = provider == "OsmDark"
                        ? ApplyDarkAviationShader(rawBmp)
                        : rawBmp;

                    StoreMemoryTile(cacheKey, finalBmp);
                    _ = Dispatcher.BeginInvoke(new Action(RenderVisibleTiles));
                }
            }
            catch
            {
                // Network offline or transient tile error
            }
            finally
            {
                InFlightDownloads.TryRemove(cacheKey, out _);
            }
        }

        /// <summary>
        /// Transforms a standard keyless OpenStreetMap tile into a dark slate aviation palette in ~0.2ms,
        /// preserving water as deep navy and rendering runways, roads, borders, and labels cleanly without any API key.
        /// </summary>
        public static BitmapSource ApplyDarkAviationShader(BitmapSource source)
        {
            var bgra = source.Format == PixelFormats.Bgra32
                ? source
                : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);

            int w = bgra.PixelWidth;
            int h = bgra.PixelHeight;
            int stride = w * 4;
            byte[] pixels = new byte[h * stride];
            bgra.CopyPixels(pixels, stride, 0);

            for (int i = 0; i < pixels.Length; i += 4)
            {
                byte b = pixels[i];
                byte g = pixels[i + 1];
                byte r = pixels[i + 2];

                // Detect OSM ocean/river blue (#aad3df) and keep it deep aviation navy
                if (b > r + 16 && b >= g - 4 && b > 140)
                {
                    pixels[i] = 45;      // B
                    pixels[i + 1] = 25;  // G
                    pixels[i + 2] = 14;  // R
                    continue;
                }

                // Detect OSM parks/forests and map to subtle dark slate-green
                if (g > r + 14 && g > b + 10)
                {
                    pixels[i] = 44;      // B
                    pixels[i + 1] = 38;  // G
                    pixels[i + 2] = 22;  // R
                    continue;
                }

                // Smoothly invert luminance into slate-blue range [24..210]
                int invR = 255 - r;
                int invG = 255 - g;
                int invB = 255 - b;

                pixels[i + 2] = (byte)Math.Clamp(22 + (int)(invR * 0.72), 20, 210); // R
                pixels[i + 1] = (byte)Math.Clamp(29 + (int)(invG * 0.75), 26, 218); // G
                pixels[i] = (byte)Math.Clamp(42 + (int)(invB * 0.78), 38, 228);     // B
            }

            var darkBmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
            darkBmp.Freeze();
            return darkBmp;
        }

        public static string BuildTileUrl(string provider, int z, int x, int y)
        {
            return provider switch
            {
                // Note: Esri REST MapServer tile order is /{z}/{y}/{x} (row, col)
                "EsriTopo" => $"https://services.arcgisonline.com/ArcGIS/rest/services/World_Topo_Map/MapServer/tile/{z}/{y}/{x}",
                _ => $"https://tile.openstreetmap.org/{z}/{x}/{y}.png"
            };
        }
    }
}
