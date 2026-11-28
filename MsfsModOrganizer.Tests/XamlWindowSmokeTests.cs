using System;
using System.Collections.Generic;
using System.IO.Abstractions.TestingHelpers;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using FluentAssertions;
using MsfsModOrganizer.Models;
using MsfsModOrganizer.Services;
using MsfsModOrganizer.Tests.Mocks;
using MsfsModOrganizer.ViewModels;
using Xunit;

namespace MsfsModOrganizer.Tests
{
    public class XamlWindowSmokeTests
    {
        private static readonly object StaLock = new();
        private static Thread? _staThread;
        private static System.Windows.Threading.Dispatcher? _staDispatcher;

        private static void RunOnSta(Action action)
        {
            EnsureStaApplication();

            Exception? captured = null;
            _staDispatcher!.Invoke(() =>
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    captured = ex;
                }
            });

            if (captured != null)
            {
                ExceptionDispatchInfo.Capture(captured).Throw();
            }
        }

        private static void EnsureStaApplication()
        {
            lock (StaLock)
            {
                if (_staDispatcher != null) return;

                using var ready = new ManualResetEventSlim(false);
                Exception? startupError = null;

                _staThread = new Thread(() =>
                {
                    try
                    {
                        if (Application.Current == null)
                        {
                            var app = new App
                            {
                                ShutdownMode = ShutdownMode.OnExplicitShutdown
                            };
                            app.InitializeComponent();
                        }
                        _staDispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
                    }
                    catch (Exception ex)
                    {
                        startupError = ex;
                    }
                    finally
                    {
                        ready.Set();
                    }

                    if (startupError == null)
                    {
                        System.Windows.Threading.Dispatcher.Run();
                    }
                })
                {
                    IsBackground = true,
                    Name = "WpfXamlSmokeTestStaThread"
                };

                _staThread.SetApartmentState(ApartmentState.STA);
                _staThread.Start();
                ready.Wait();

                if (startupError != null)
                {
                    ExceptionDispatchInfo.Capture(startupError).Throw();
                }
            }
        }

        private static void MeasureAndArrangeWindow(Window window)
        {
            double width = double.IsNaN(window.Width) || window.Width <= 0 ? 900 : window.Width;
            double height = double.IsNaN(window.Height) || window.Height <= 0 ? 650 : window.Height;
            window.ApplyTemplate();
            window.Measure(new Size(width, height));
            window.Arrange(new Rect(0, 0, width, height));
            window.UpdateLayout();
        }

        [Fact]
        public void AppResources_AndThemeSwitching_LoadWithoutXamlErrors()
        {
            RunOnSta(() =>
            {
                Application.Current.Should().NotBeNull();
                Application.Current!.Resources["PrimaryActionButtonStyle"].Should().NotBeNull();
                Application.Current.Resources["SecondaryActionButtonStyle"].Should().NotBeNull();
                Application.Current.Resources["AppCardStyle"].Should().NotBeNull();

                App.ApplyTheme("light");
                Application.Current.Resources["BrandAvionicsDark"].Should().NotBeNull();

                App.ApplyTheme("dark");
                Application.Current.Resources["BrandAvionicsDark"].Should().NotBeNull();
            });
        }

        [Fact]
        public void MainWindow_InstantiatesAndRendersModTemplatesWithoutXamlErrors()
        {
            RunOnSta(() =>
            {
                var fs = new MockFileSystem();
                var db = new MockDatabaseBuilder().SetupDefaults().Object;
                var settings = new SettingsManager(@"C:\test\settings.json", fs);
                var organizer = new ModOrganizer(db, fs, settings.Current);
                var vm = new MainViewModel(settings, db, organizer, autoInitializeDatabase: false);

                // Populate rows covering every status pill & inspector state to exercise DataTemplates and Styles
                vm.Mods.Add(new Mod(@"C:\src\ready-mod", "ready-mod") { Category = "aircraft", SimVersion = "2024", TargetPath = @"C:\tgt\ready-mod" });
                vm.Mods.Add(new Mod(@"C:\src\update-mod", "update-mod") { Category = "scenery", IsUpdate = true, PackageVersion = "2.0.0", TargetVersion = "1.0.0", TargetPath = @"C:\tgt\update-mod" });
                vm.Mods.Add(new Mod(@"C:\src\conflict-mod", "conflict-mod") { Category = "scenery", IsConflict = true, ConflictReason = "Airport collision", ConflictGroupKey = "KJFK", TargetPath = @"C:\tgt\conflict-mod" });
                vm.UpdateSelectedMods(new[] { vm.Mods[0] });
                vm.CanOpenSelectedManual.Should().BeFalse("selected mod has no companion manual");
                vm.GroupByMode = "Type";
                vm.Library.GroupByMode = "Type";

                var window = new MainWindow(vm);
                MeasureAndArrangeWindow(window);
                vm.GroupConflicts = true;
                window.UpdateLayout();
                window.Close();
            });
        }

        [Fact]
        public void AllDialogWindows_InstantiateAndLayoutWithoutXamlErrors()
        {
            RunOnSta(() =>
            {
                var fs = new MockFileSystem();
                var db = new MockDatabaseBuilder().SetupDefaults().Object;
                var settings = new SettingsManager(@"C:\test\settings.json", fs);
                var overrides = new OverrideManager(@"C:\test\overrides.json", fs);

                var sampleMod = new Mod(@"C:\src\kjfk-mod", "kjfk-mod")
                {
                    Category = "scenery",
                    IsConflict = true,
                    ConflictReason = "Test conflict",
                    TargetPath = @"C:\tgt\kjfk-mod"
                };
                var fixMod = new Mod(@"C:\src\kjfk-gsx", "kjfk-gsx")
                {
                    Category = "scenery",
                    IgnoreIcaoConflict = true,
                    TargetPath = @"C:\tgt\kjfk-gsx"
                };
                var allMods = new List<Mod> { sampleMod, fixMod };

                var installedVm = new InstalledModsViewModel(@"C:\nonexistent_test_target", db);
                installedVm.MapPins.Add(new MapAirportPin
                {
                    Icao = "KJFK",
                    AirportName = "John F Kennedy Intl",
                    ModName = "inibuilds-kjfk",
                    Version = "2.1.0",
                    Creator = "iniBuilds",
                    Latitude = 40.6413,
                    Longitude = -73.7781,
                    Mod = sampleMod,
                    Mods = new List<Mod> { sampleMod, fixMod }
                });
                installedVm.GroupConflicts = true;

                Window[] dialogs =
                {
                    new SettingsWindow(settings),
                    new ConflictResolutionWindow(new ConflictResolutionViewModel(sampleMod, allMods, overrides: overrides)),
                    new MetadataEditorWindow(new MetadataEditorViewModel(db, overrides, allMods)),
                    new InstalledModsWindow(installedVm),
                    new DryRunWindow(allMods),
                    new PasswordPromptWindow("sample_archive.7z"),
                    new ManualWindow()
                };

                foreach (var dialog in dialogs)
                {
                    MeasureAndArrangeWindow(dialog);
                    dialog.Close();
                }
            });
        }

        [Fact]
        public void InstalledModsWindow_With1000ModsAnd700Pins_RendersQuicklyWithoutFreezing()
        {
            RunOnSta(() =>
            {
                var db = new MockDatabaseBuilder().SetupDefaults().Object;
                var vm = new InstalledModsViewModel(@"C:\nonexistent_test_target", db);

                var sw = System.Diagnostics.Stopwatch.StartNew();

                var generatedMods = new List<Mod>(1000);
                for (int i = 0; i < 1000; i++)
                {
                    generatedMods.Add(new Mod($@"C:\tgt\mod-{i}", $"mod-{i:D4}")
                    {
                        Category = i % 2 == 0 ? "scenery" : "aircraft",
                        PackageVersion = "1.0.0",
                        ThumbnailPath = $@"C:\fake\thumb-{i}.jpg"
                    });
                }
                vm.InstalledMods.ReplaceAll(generatedMods);

                var pins = new List<MapAirportPin>(700);
                for (int i = 0; i < 700; i++)
                {
                    pins.Add(new MapAirportPin
                    {
                        Icao = $"K{i:D3}",
                        AirportName = $"Airport {i}",
                        ModName = $"mod-{i:D4}",
                        Version = "1.0.0",
                        Latitude = -50.0 + (i % 120),
                        Longitude = -160.0 + ((i * 3) % 320),
                        ThumbnailPath = $@"C:\fake\thumb-{i}.jpg",
                        Mod = vm.InstalledMods[i]
                    });
                }
                vm.MapPins = new System.Collections.ObjectModel.ObservableCollection<MapAirportPin>(pins);

                var window = new InstalledModsWindow(vm);
                MeasureAndArrangeWindow(window);

                // Switch to Tab 2 (Scenery World Explorer) and verify map pin rendering & splitter layout
                var tabs = FindVisualChild<System.Windows.Controls.TabControl>((DependencyObject)window.Content);
                tabs.Should().NotBeNull();
                tabs!.SelectedIndex = 1;
                var tab2Content = (UIElement)((System.Windows.Controls.TabItem)tabs.Items[1]).Content;
                tab2Content.Measure(new Size(1160, 560));
                tab2Content.Arrange(new Rect(0, 0, 1160, 560));
                window.UpdateLayout();

                var splitter = FindVisualChild<System.Windows.Controls.GridSplitter>(tab2Content);
                splitter.Should().NotBeNull("Scenery World Explorer should have a draggable GridSplitter between the airport selector and map");
                splitter!.ResizeDirection.Should().Be(System.Windows.Controls.GridResizeDirection.Columns);

                sw.Stop();
                window.Close();

                sw.ElapsedMilliseconds.Should().BeLessThan(2000, "rendering 1,000 mods and 700 map pins must never freeze the UI thread");
            });
        }

        [Fact]
        public void ClickingMapPin_ExpandsHierarchyAndSelectsAirportInSceneryTreeWithoutOpeningFolder()
        {
            RunOnSta(() =>
            {
                var db = new MockDatabaseBuilder().SetupDefaults().Object;
                var vm = new InstalledModsViewModel(@"C:\nonexistent_test_target", db);

                var jfkMod = new Mod(@"C:\tgt\inibuilds-kjfk", "inibuilds-kjfk")
                {
                    Category = "scenery",
                    PackageVersion = "2.1.0",
                    AirportCodes = new List<string> { "KJFK" }
                };

                var treeNodes = vm.BuildSceneryHierarchy(new List<Mod> { jfkMod }, out var pins);
                vm.SceneryTree = new System.Collections.ObjectModel.ObservableCollection<SceneryTreeNode>(treeNodes);
                vm.MapPins = new System.Collections.ObjectModel.ObservableCollection<MapAirportPin>(pins);
                vm.MapZoom = 5.0;

                var window = new InstalledModsWindow(vm)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -10000,
                    Top = -10000,
                    ShowInTaskbar = false,
                    ShowActivated = false
                };
                window.Show();
                window.UpdateLayout();

                var tabs = FindVisualChild<System.Windows.Controls.TabControl>(window)!;
                tabs.SelectedIndex = 1;
                window.UpdateLayout();

                var map = FindVisualChild<Controls.SlippyMapControl>(window)!;
                map.RaiseModPinClicked(jfkMod);
                window.UpdateLayout();

                var treeView = FindVisualChild<System.Windows.Controls.TreeView>(window)!;
                var selectedNode = treeView.SelectedItem as SceneryTreeNode;
                selectedNode.Should().NotBeNull("clicking a map pin should expand and select the airport in the left SceneryTreeView");
                selectedNode!.Mod.Should().BeSameAs(jfkMod);
                vm.SceneryTree[0].IsExpanded.Should().BeTrue("Continent node should be expanded");
                vm.SceneryTree[0].Children[0].IsExpanded.Should().BeTrue("Country node should be expanded");
                vm.SceneryTree[0].Children[0].Children[0].IsExpanded.Should().BeTrue("Region node should be expanded");
                vm.SelectedMod.Should().BeSameAs(jfkMod, "selecting in the tree should also update SelectedMod for footer actions");
                vm.MapZoom.Should().Be(5.0, "clicking a pin to inspect it in the tree must not reset or force-jump map zoom");

                window.Close();
            });
        }

        [Fact]
        public void ManualWindow_CloseButton_ClosesNonModalWindow()
        {
            RunOnSta(() =>
            {
                var manual = new ManualWindow
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -10000,
                    Top = -10000,
                    ShowInTaskbar = false,
                    ShowActivated = false
                };

                bool closed = false;
                manual.Closed += (_, _) => closed = true;
                manual.Show();
                manual.UpdateLayout();

                var closeBtn = manual.FindName("CloseButton") as System.Windows.Controls.Button;
                closeBtn.Should().NotBeNull();
                closeBtn!.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

                closed.Should().BeTrue("clicking the Close button on a non-modal User Guide window must close it");
            });
        }

        [Fact]
        public void ManualWindow_NavigatesAll7ChaptersIncludingAboutAndFiltersLiveSearch()
        {
            RunOnSta(() =>
            {
                var manual = new ManualWindow(initialChapter: 6);
                MeasureAndArrangeWindow(manual);

                var counter = manual.FindName("ChapterCounterText") as System.Windows.Controls.TextBlock;
                var searchBox = manual.FindName("GuideSearchTextBox") as System.Windows.Controls.TextBox;
                var noResults = manual.FindName("NoSearchResultsPanel") as System.Windows.Controls.Border;

                counter!.Text.Should().Be("Chapter 7 of 7");

                for (int i = 0; i < 7; i++)
                {
                    manual.SelectChapter(i);
                    manual.UpdateLayout();
                    counter.Text.Should().Be($"Chapter {i + 1} of 7");
                }

                // Live search across all chapters should find matching cards (including About & Licenses)
                searchBox!.Text = "LGPL";
                manual.UpdateLayout();
                noResults!.Visibility.Should().Be(Visibility.Collapsed);
                counter.Text.Should().Contain("match");

                // Unmatched query should show empty state
                searchBox.Text = "zzznonexistenttopic999";
                manual.UpdateLayout();
                noResults.Visibility.Should().Be(Visibility.Visible);

                // Clearing search restores active chapter cleanly
                searchBox.Text = string.Empty;
                manual.UpdateLayout();
                noResults.Visibility.Should().Be(Visibility.Collapsed);
                counter.Text.Should().Be("Chapter 7 of 7");

                System.IO.File.Exists(System.IO.Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.txt"))
                    .Should().BeTrue("THIRD-PARTY-NOTICES.txt should be copied into the build output directory");

                manual.Close();
            });
        }

        [Fact]
        public void InstalledModsWindow_PersistsSplitterWidthAndRendersStorageAndHistoryTabs()
        {
            RunOnSta(() =>
            {
                var fs = new MockFileSystem();
                var db = new MockDatabaseBuilder().SetupDefaults().Object;
                var settings = new SettingsManager(@"C:\test\layout_settings.json", fs);
                settings.Current.ScenerySplitterWidth = 425;
                settings.Current.InstalledWindowWidth = 1300;
                settings.Current.InstalledWindowHeight = 810;

                var organizer = new ModOrganizer(db, fs, settings.Current);
                var vm = new InstalledModsViewModel(@"C:\nonexistent_test_target", db, organizer, settings);
                vm.InstalledMods.ReplaceAll(new[]
                {
                    new Mod(@"C:\tgt\big-scenery", "big-scenery") { Category = "scenery", TotalPackageSizeBytes = 5L * 1024 * 1024 * 1024 },
                    new Mod(@"C:\tgt\unused-lib", "unused-lib") { Category = "library", TotalPackageSizeBytes = 250L * 1024 * 1024 }
                });
                ModOrganizer.PopulateReverseDependencies(vm.InstalledMods);
                vm.UpdateStorageBreakdown();

                var window = new InstalledModsWindow(vm)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -10000,
                    Top = -10000,
                    ShowInTaskbar = false,
                    ShowActivated = false
                };
                window.Show();
                window.UpdateLayout();

                var col = window.FindName("AirportSelectorColumn") as System.Windows.Controls.ColumnDefinition;
                col.Should().NotBeNull();
                col!.Width.Value.Should().Be(425, "saved ScenerySplitterWidth should be restored on open");

                var tabs = window.FindName("WorkspaceTabs") as System.Windows.Controls.TabControl;
                tabs.Should().NotBeNull();
                tabs!.Items.Count.Should().Be(4);

                // Render Tab 3 (Storage & Libraries) and Tab 4 (Install History)
                tabs.SelectedIndex = 2;
                window.UpdateLayout();
                tabs.SelectedIndex = 3;
                window.UpdateLayout();

                // Simulate user dragging splitter to 480px and closing window
                col.Width = new GridLength(480);
                window.Close();

                settings.Current.ScenerySplitterWidth.Should().Be(480, "closing InstalledModsWindow should save updated splitter width");
            });
        }

        [Fact]
        public void MainWindow_UnifiedWorkspace_SwitchesAll5ViewsPinSelectsTreeAndSavesSplitter()
        {
            RunOnSta(() =>
            {
                var fs = new MockFileSystem();
                var db = new MockDatabaseBuilder().SetupDefaults().Object;
                var settings = new SettingsManager(@"C:\test\unified_settings.json", fs);
                settings.Current.ScenerySplitterWidth = 410;
                var organizer = new ModOrganizer(db, fs, settings.Current);
                var vm = new MainViewModel(settings, db, organizer, autoInitializeDatabase: false);

                var jfkMod = new Mod(@"C:\tgt\inibuilds-kjfk", "inibuilds-kjfk")
                {
                    Category = "scenery",
                    PackageVersion = "2.1.0",
                    TotalPackageSizeBytes = 3L * 1024 * 1024 * 1024,
                    AirportCodes = new List<string> { "KJFK" },
                    IsLinked = true
                };

                vm.Library.InstalledMods.ReplaceAll(new[] { jfkMod });
                var treeNodes = vm.Library.BuildSceneryHierarchy(new List<Mod> { jfkMod }, out var pins);
                vm.Library.SceneryTree = new System.Collections.ObjectModel.ObservableCollection<SceneryTreeNode>(treeNodes);
                vm.Library.RefreshTreeLinkStates();
                vm.Library.MapPins = new System.Collections.ObjectModel.ObservableCollection<MapAirportPin>(pins);
                vm.Library.UpdateStorageBreakdown();

                var window = new MainWindow(vm)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -10000,
                    Top = -10000,
                    ShowInTaskbar = false,
                    ShowActivated = false
                };
                window.Show();
                window.UpdateLayout();

                // Verify switching across all 5 unified sections renders cleanly
                foreach (var section in new[] { "Install", "Library", "World", "Storage", "History", "World" })
                {
                    vm.NavigateSection(section);
                    window.UpdateLayout();
                }

                // Verify World Explorer pin click selects airport in left tree directly inside MainWindow
                var map = window.FindName("WorldMap") as Controls.SlippyMapControl;
                map.Should().NotBeNull();
                map!.RaiseModPinClicked(jfkMod);
                window.UpdateLayout();

                var treeView = window.FindName("SceneryTreeView") as System.Windows.Controls.TreeView;
                (treeView!.SelectedItem as SceneryTreeNode)?.Mod.Should().BeSameAs(jfkMod);
                vm.Library.SelectedMod.Should().BeSameAs(jfkMod);

                // Verify splitter width restored & persisted on close
                var col = window.FindName("AirportSelectorColumn") as System.Windows.Controls.ColumnDefinition;
                col!.Width.Value.Should().Be(410);
                col.Width = new GridLength(465);

                window.Close();
                settings.Current.ScenerySplitterWidth.Should().Be(465);
            });
        }

        [Fact]
        public void SettingsWindow_NavigatesAll4Sections_UpdatesLivePreviewAndTracksSceneryStructureChanges()
        {
            RunOnSta(() =>
            {
                var fs = new MockFileSystem();
                var db = new MockDatabaseBuilder().SetupDefaults().Object;
                var settings = new SettingsManager(@"C:\test\settings_nav.json", fs);
                settings.Current.SceneryRegionMode = "All";

                var window = new SettingsWindow(settings, db);
                MeasureAndArrangeWindow(window);

                // Navigate all 4 left-rail sections cleanly
                for (int i = 0; i < 4; i++)
                {
                    window.SelectSection(i);
                    window.UpdateLayout();
                }

                // Switch to Scenery Folders section and select "Only Selected Countries" (index 1)
                window.SelectSection(1);
                var modeBox = window.FindName("SceneryRegionModeComboBox") as System.Windows.Controls.ComboBox;
                var countriesBox = window.FindName("SceneryRegionCountriesTextBox") as System.Windows.Controls.TextBox;
                var usPreview = window.FindName("PreviewUsPathText") as System.Windows.Controls.TextBlock;
                var nlPreview = window.FindName("PreviewNlPathText") as System.Windows.Controls.TextBlock;

                modeBox!.SelectedIndex = 1; // SelectedOnly
                countriesBox!.Text = "United States, BogusCountry";
                window.UpdateLayout();

                // Invalid country should block saving
                window.TrySaveSettings(showValidationPopup: false).Should().BeFalse();

                // Fixing to valid US should update live preview (US has State, NL does not) and mark SceneryStructureChanged
                countriesBox.Text = "United States";
                window.UpdateLayout();

                usPreview!.Text.Should().Contain(@"United States\New York\inibuilds-kjfk");
                nlPreview!.Text.Should().NotContain("North Holland");

                window.TrySaveSettings(showValidationPopup: false).Should().BeTrue();
                window.SceneryStructureChanged.Should().BeTrue();
                settings.Current.SceneryRegionMode.Should().Be("SelectedOnly");
                settings.Current.SceneryRegionCountries.Should().Be("US");

                window.Close();
            });
        }

        private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
                if (child is T match) return match;
                var nested = FindVisualChild<T>(child);
                if (nested != null) return nested;
            }
            return null;
        }
    }
}
