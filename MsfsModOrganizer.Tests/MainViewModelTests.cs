using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using MsfsModOrganizer.Models;
using MsfsModOrganizer.Services;
using MsfsModOrganizer.Tests.Mocks;
using MsfsModOrganizer.ViewModels;
using Xunit;

namespace MsfsModOrganizer.Tests
{
    public class MainViewModelTests : IDisposable
    {
        private readonly string _tempRoot;
        private readonly string _sourceDir;
        private readonly string _targetDir;

        public MainViewModelTests()
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), $"HangarSort_MainVmTests_{Guid.NewGuid():N}");
            _sourceDir = Path.Combine(_tempRoot, "Source");
            _targetDir = Path.Combine(_tempRoot, "Target");
            Directory.CreateDirectory(_sourceDir);
            Directory.CreateDirectory(_targetDir);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_tempRoot))
                    Directory.Delete(_tempRoot, true);
            }
            catch { }
        }

        private static void FlushUiDispatcherIfPresent()
        {
            var app = System.Windows.Application.Current;
            if (app != null)
            {
                app.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            }
        }

        private static void CreateModPackage(string dir, string title, string contentType = "SCENERY", string version = "1.0.0", bool includeLayout = true)
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "manifest.json"),
                $$"""{"content_type":"{{contentType}}","title":"{{title}}","creator":"TestDev","package_version":"{{version}}"}""");
            if (includeLayout)
            {
                File.WriteAllText(Path.Combine(dir, "layout.json"), """{"content":[]}""");
            }
            else
            {
                File.WriteAllText(Path.Combine(dir, "layout.json"), "{ invalid json !!!");
                File.WriteAllText(Path.Combine(dir, "sample.bgl"), "bytes");
            }
        }

        [Fact]
        public void NavigateSection_UpdatesAllSectionFlagsCorrectly()
        {
            var fs = new MockFileSystem();
            var db = new Mock<IModDatabase>().Object;
            var settings = new SettingsManager(@"C:\cfg\settings.json", fs);
            var organizer = new ModOrganizer(db, fs, settings.Current);
            var vm = new MainViewModel(settings, db, organizer, autoInitializeDatabase: false);

            vm.IsInstallSection.Should().BeTrue();

            vm.NavigateSection("Library");
            vm.IsLibrarySection.Should().BeTrue();
            vm.IsInstallSection.Should().BeFalse();

            vm.NavigateSection("World");
            vm.IsWorldExplorerSection.Should().BeTrue();

            vm.NavigateSection("Storage");
            vm.IsStorageSection.Should().BeTrue();

            vm.NavigateSection("History");
            vm.IsHistorySection.Should().BeTrue();

            vm.NavigateSection("UnknownFallback");
            vm.IsInstallSection.Should().BeTrue();
        }

        [Fact]
        public void FilteringAndGrouping_AllCategorySimAndSearchPaths_WorkAccurately()
        {
            var fs = new MockFileSystem();
            var db = new MockDatabaseBuilder().SetupDefaults().Object;
            var settings = new SettingsManager(@"C:\cfg\settings.json", fs);
            var organizer = new ModOrganizer(db, fs, settings.Current);
            var vm = new MainViewModel(settings, db, organizer, autoInitializeDatabase: false);

            var conflictMod = new Mod(@"C:\src\kjfk", "inibuilds-kjfk")
            {
                Category = "scenery",
                Title = "JFK",
                Creator = "iniBuilds",
                SimVersion = "2024",
                IsConflict = true,
                ConflictGroupKey = "KJFK",
                AirportCodes = new List<string> { "KJFK" }
            };
            var updateMod = new Mod(@"C:\src\eham", "flytampa-eham")
            {
                Category = "scenery",
                Title = "Schiphol",
                Creator = "FlyTampa",
                SimVersion = "2020",
                IsUpdate = true,
                AirportCodes = new List<string> { "EHAM" }
            };
            var skippedMod = new Mod(@"C:\src\skip", "skipped-util")
            {
                Category = "utility",
                SimVersion = "2024",
                Resolution = ConflictResolution.Skip
            };
            var warningMod = new Mod(@"C:\src\a320", "fenix-a320")
            {
                Category = "aircraft",
                SimVersion = "2024"
            };
            warningMod.Warnings.Add("Missing layout.json");

            vm.Mods.ReplaceAll(new[] { conflictMod, updateMod, skippedMod, warningMod });

            vm.CategoryFilter = "Conflicts";
            vm.FilteredMods.Cast<Mod>().Should().ContainSingle().Which.Should().BeSameAs(conflictMod);

            vm.CategoryFilter = "Unresolved";
            vm.FilteredMods.Cast<Mod>().Should().ContainSingle().Which.Should().BeSameAs(conflictMod);

            vm.CategoryFilter = "Updates";
            vm.FilteredMods.Cast<Mod>().Should().ContainSingle().Which.Should().BeSameAs(updateMod);

            vm.CategoryFilter = "Skipped";
            vm.FilteredMods.Cast<Mod>().Should().ContainSingle().Which.Should().BeSameAs(skippedMod);

            vm.CategoryFilter = "Warnings";
            vm.FilteredMods.Cast<Mod>().Should().ContainSingle().Which.Should().BeSameAs(warningMod);

            vm.CategoryFilter = "Aircraft";
            vm.FilteredMods.Cast<Mod>().Should().ContainSingle().Which.Should().BeSameAs(warningMod);

            vm.CategoryFilter = "All";
            vm.SimVersionFilter = "2020";
            vm.FilteredMods.Cast<Mod>().Should().ContainSingle().Which.Should().BeSameAs(updateMod);

            vm.SimVersionFilter = "All";
            vm.SearchQuery = "FlyTampa";
            vm.FilteredMods.Cast<Mod>().Should().ContainSingle().Which.Should().BeSameAs(updateMod);

            vm.SearchQuery = "KJFK";
            vm.FilteredMods.Cast<Mod>().Should().ContainSingle().Which.Should().BeSameAs(conflictMod);

            vm.SearchQuery = "";
            vm.GroupByMode = "Type";
            vm.GroupConflicts.Should().BeFalse();
            vm.FilteredMods.GroupDescriptions.Should().ContainSingle();
            var typeGroups = vm.FilteredMods.Groups.Cast<System.Windows.Data.CollectionViewGroup>().Select(g => g.Name?.ToString()).ToList();
            typeGroups.Should().ContainInOrder("Aircraft", "Scenery", "Utility");

            vm.GroupConflicts = true;
            vm.GroupByMode.Should().Be("Conflicts");
            vm.FilteredMods.GroupDescriptions.Should().HaveCount(1);
            vm.GroupConflicts = false;
            vm.GroupByMode.Should().Be("None");
            vm.FilteredMods.GroupDescriptions.Should().BeEmpty();
        }

        [Fact]
        public void UpdateSelectedMods_AndLogRingBuffer_UpdateInspectorAndTrimLogs()
        {
            var fs = new MockFileSystem();
            var db = new Mock<IModDatabase>().Object;
            var settings = new SettingsManager(@"C:\cfg\settings.json", fs);
            var organizer = new ModOrganizer(db, fs, settings.Current);
            var vm = new MainViewModel(settings, db, organizer, autoInitializeDatabase: false);

            var modA = new Mod(@"C:\src\a", "mod-a");
            modA.CompanionFiles.Add(@"C:\src\a\manual.pdf");
            var modB = new Mod(@"C:\src\b", "mod-b");

            vm.UpdateSelectedMods(new List<Mod> { modA, modB });
            vm.SelectedModsCount.Should().Be(2);
            vm.HasSelectedMods.Should().BeTrue();
            vm.CanOrganizeSelected.Should().BeTrue();
            vm.HasInspectorMod.Should().BeTrue();
            vm.SelectedInspectorMod.Should().BeSameAs(modA);
            vm.CanOpenSelectedManual.Should().BeTrue();
            vm.OrganizeSelectedButtonText.Should().Be("Move / Update Selected (2)");

            vm.UpdateSelectedMods(null);
            vm.SelectedModsCount.Should().Be(0);
            vm.HasInspectorMod.Should().BeFalse();
            vm.OrganizeSelectedButtonText.Should().Be("Move / Update Selected");

            // Exercise ring buffer trimming beyond 500 lines
            for (int i = 0; i < 515; i++)
            {
                vm.Log($"Entry {i}");
            }
            FlushUiDispatcherIfPresent();
            vm.LogOutput.Should().Contain("Entry 514");
            vm.LogOutput.Should().NotContain("Entry 0\n");

            vm.ClearLog();
            vm.LogOutput.Should().BeEmpty();
        }

        [Fact]
        public void ToggleSkip_ToggleIgnoreIcao_AndKeepVersion_ResolveConflictsCorrectly()
        {
            var fs = new MockFileSystem();
            var db = new MockDatabaseBuilder().SetupDefaults().Object;
            var settings = new SettingsManager(@"C:\cfg\settings.json", fs);
            settings.Current.TargetPath = @"C:\tgt";
            var organizer = new ModOrganizer(db, fs, settings.Current);
            var vm = new MainViewModel(settings, db, organizer, autoInitializeDatabase: false);

            var dupV1 = new Mod(@"C:\src\v1\kjfk-mod", "kjfk-mod")
            {
                Category = "scenery",
                PackageVersion = "1.0.0",
                AirportCodes = new List<string> { "KJFK" },
                TargetPath = @"C:\tgt\kjfk-mod"
            };
            var dupV2 = new Mod(@"C:\src\v2\kjfk-mod", "kjfk-mod")
            {
                Category = "scenery",
                PackageVersion = "2.0.0",
                AirportCodes = new List<string> { "KJFK" },
                TargetPath = @"C:\tgt\kjfk-mod"
            };
            var gsx = new Mod(@"C:\src\kjfk-gsx", "kjfk-gsx")
            {
                Category = "scenery",
                PackageVersion = "1.0.0",
                AirportCodes = new List<string> { "KJFK" },
                TargetPath = @"C:\tgt\kjfk-gsx"
            };

            vm.Mods.ReplaceAll(new[] { dupV1, dupV2, gsx });
            vm.ReCheckConflicts(vm.Mods, @"C:\tgt");

            // KeepVersion chooses dupV2 and skips dupV1
            vm.KeepVersion(dupV2);
            dupV2.IsManuallySelectedVersion.Should().BeTrue();
            dupV1.IsSkipped.Should().BeTrue();

            // ToggleIgnoreIcaoConflict clears ICAO conflict on gsx
            vm.ToggleIgnoreIcaoConflict(gsx);
            gsx.IgnoreIcaoConflict.Should().BeTrue();
            gsx.IsConflict.Should().BeFalse();

            // ToggleSkipMod marks and then un-skips dupV2
            vm.ToggleSkipMod(dupV2);
            dupV2.IsSkipped.Should().BeTrue();
            vm.ToggleSkipMod(dupV2);
            dupV2.IsSkipped.Should().BeFalse();
        }

        private static void RunAsyncOnStaDispatcher(Func<Task> asyncBody)
        {
            Exception? captured = null;
            var thread = new System.Threading.Thread(() =>
            {
                var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
                System.Threading.SynchronizationContext.SetSynchronizationContext(
                    new System.Windows.Threading.DispatcherSynchronizationContext(dispatcher));

                var frame = new System.Windows.Threading.DispatcherFrame();
                dispatcher.BeginInvoke(new Action(async () =>
                {
                    try
                    {
                        await asyncBody();
                    }
                    catch (Exception ex)
                    {
                        captured = ex;
                    }
                    finally
                    {
                        frame.Continue = false;
                    }
                }));
                System.Windows.Threading.Dispatcher.PushFrame(frame);
            });
            thread.SetApartmentState(System.Threading.ApartmentState.STA);
            thread.Start();
            thread.Join();

            if (captured != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(captured).Throw();
            }
        }

        [Fact]
        public void ScanDirectory_HandleDroppedPaths_AndRebuildLayout_WorkEndToEnd()
        {
            RunAsyncOnStaDispatcher(async () =>
            {
                var db = new MockDatabaseBuilder().SetupDefaults().Object;
                var settings = new SettingsManager(Path.Combine(_tempRoot, "settings.json"));
                settings.Current.SourcePath = _sourceDir;
                settings.Current.TargetPath = _targetDir;

                var organizer = new ModOrganizer(db, settings: settings.Current);
                var vm = new MainViewModel(settings, db, organizer, autoInitializeDatabase: false);

                // 1. Scan empty source folder -> populates friendly empty-state message
                await vm.ScanDirectoryAsync();
                vm.TotalCount.Should().Be(0);
                vm.EmptyStateTitle.Should().Contain("No New Addons Found");

                // 2. Drop an external mod folder into Source -> moves into Source and auto-scans!
                var externalStaging = Path.Combine(_tempRoot, "ExternalDrop", "kjfk-broken-layout");
                CreateModPackage(externalStaging, "KJFK Broken Layout", "SCENERY", "1.0.0", includeLayout: false);

                await vm.HandleDroppedPathsAsync(new[] { externalStaging });

                vm.Mods.Should().ContainSingle(m => m.Name == "kjfk-broken-layout");
                vm.TotalCount.Should().Be(1);
                var scannedMod = vm.Mods[0];
                scannedMod.HasLayoutIssue.Should().BeTrue();
                scannedMod.HasWarnings.Should().BeTrue();

                // 3. Rebuild layout.json via MainViewModel command
                await vm.RebuildLayoutAsync(scannedMod);
                scannedMod.HasLayoutIssue.Should().BeFalse();
                scannedMod.HasWarnings.Should().BeFalse();
                File.Exists(Path.Combine(scannedMod.Path, "layout.json")).Should().BeTrue();
                vm.LatestActivityMessage.Should().Contain("Rebuilt layout.json");
            });
        }

        [Fact]
        public async Task HandleDroppedPaths_WhenSourceEmpty_AdoptsPlainFolderAsSource()
        {
            var db = new Mock<IModDatabase>().Object;
            var settings = new SettingsManager(Path.Combine(_tempRoot, "settings2.json"));
            var organizer = new ModOrganizer(db, settings: settings.Current);
            var vm = new MainViewModel(settings, db, organizer, autoInitializeDatabase: false);

            vm.SourceDirectory = string.Empty;
            vm.TargetDirectory = string.Empty;

            var dropFolder = Path.Combine(_tempRoot, "AdoptedSource");
            Directory.CreateDirectory(dropFolder);

            await vm.HandleDroppedPathsAsync(new[] { dropFolder });

            vm.SourceDirectory.Should().Be(dropFolder);
            settings.Current.SourcePath.Should().Be(dropFolder);
        }

        [Fact]
        public void GuardPaths_LaunchAppAndShowInstalledMods_ReportFriendlyActivityMessages()
        {
            var fs = new MockFileSystem();
            var db = new Mock<IModDatabase>().Object;
            var settings = new SettingsManager(@"C:\cfg\settings.json", fs);
            var organizer = new ModOrganizer(db, fs, settings.Current);
            var vm = new MainViewModel(settings, db, organizer, autoInitializeDatabase: false);

            vm.LaunchApp();
            vm.LatestActivityMessage.Should().Contain("Configure an External Tool");

            settings.Current.LaunchAppPath = @"C:\nonexistent\tool.exe";
            vm.LaunchApp();
            vm.LatestActivityMessage.Should().Contain("External tool not found");

            vm.TargetDirectory = string.Empty;
            vm.ShowInstalledMods();
            vm.LatestActivityMessage.Should().Contain("set your Target Folder");
            vm.IsInstallSection.Should().BeTrue();

            vm.TargetDirectory = @"C:\tgt";
            vm.ShowInstalledMods();
            vm.IsLibrarySection.Should().BeTrue();

            // Safe no-op when no active operation
            vm.CancelOperation();
        }
    }
}
