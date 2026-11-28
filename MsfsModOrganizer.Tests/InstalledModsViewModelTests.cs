using System;
using System.Collections.Generic;
using System.IO;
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
    public class InstalledModsViewModelTests : IDisposable
    {
        private readonly string _tempRoot;
        private readonly string _targetDir;
        private readonly string _communityDir;

        public InstalledModsViewModelTests()
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), $"HangarSort_InstalledVmTests_{Guid.NewGuid():N}");
            _targetDir = Path.Combine(_tempRoot, "Target");
            _communityDir = Path.Combine(_tempRoot, "Community");
            Directory.CreateDirectory(_targetDir);
            Directory.CreateDirectory(_communityDir);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_communityDir))
                {
                    foreach (var dir in Directory.GetDirectories(_communityDir))
                    {
                        var info = new DirectoryInfo(dir);
                        if (info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                            Directory.Delete(dir, false);
                    }
                }
                if (Directory.Exists(_tempRoot))
                    Directory.Delete(_tempRoot, true);
            }
            catch { }
        }

        private string CreateInstalledModFolder(string relativePath, string title, string contentType = "SCENERY", string version = "1.0.0")
        {
            var fullPath = Path.Combine(_targetDir, relativePath);
            Directory.CreateDirectory(fullPath);
            File.WriteAllText(Path.Combine(fullPath, "manifest.json"),
                $$"""{"content_type":"{{contentType}}","title":"{{title}}","creator":"TestDev","package_version":"{{version}}"}""");
            File.WriteAllText(Path.Combine(fullPath, "layout.json"), """{"content":[]}""");
            return fullPath;
        }

        [Fact]
        public void Filtering_AllCategorySimAndSearchBranches_FilterAccurately()
        {
            var db = new MockDatabaseBuilder().SetupDefaults().Object;
            var vm = new InstalledModsViewModel(_targetDir, db, autoLoad: false);

            var linkedScenery = new Mod(Path.Combine(_targetDir, "eham"), "flytampa-eham")
            {
                Category = "scenery",
                Title = "Amsterdam Schiphol",
                Creator = "FlyTampa",
                SimVersion = "2024",
                IsLinked = true,
                TotalPackageSizeBytes = 2L * 1024 * 1024 * 1024,
                AirportCodes = new List<string> { "EHAM" }
            };
            var conflictedScenery = new Mod(Path.Combine(_targetDir, "kjfk"), "inibuilds-kjfk")
            {
                Category = "scenery",
                Title = "JFK Airport",
                Creator = "iniBuilds",
                SimVersion = "2020",
                IsLinked = false,
                IsConflict = true,
                ConflictGroupKey = "KJFK",
                AirportCodes = new List<string> { "KJFK" }
            };
            var gsxFix = new Mod(Path.Combine(_targetDir, "kjfk-gsx"), "kjfk-gsx-fix")
            {
                Category = "scenery",
                SimVersion = "2024",
                IgnoreIcaoConflict = true
            };
            var brokenAircraft = new Mod(Path.Combine(_targetDir, "a320"), "fenix-a320")
            {
                Category = "aircraft",
                SimVersion = "2024"
            };
            brokenAircraft.Warnings.Add("Missing layout.json");
            brokenAircraft.RequiredByMods.Add("klm-livery");

            vm.InstalledMods.ReplaceAll(new[] { linkedScenery, conflictedScenery, gsxFix, brokenAircraft });

            vm.CategoryFilter = "Linked (Active)";
            vm.FilteredMods.Cast<Mod>().Should().ContainSingle().Which.Should().BeSameAs(linkedScenery);

            vm.CategoryFilter = "Unlinked (Disabled)";
            vm.FilteredMods.Cast<Mod>().Should().HaveCount(3);

            vm.CategoryFilter = "Conflicts";
            vm.FilteredMods.Cast<Mod>().Should().ContainSingle().Which.Should().BeSameAs(conflictedScenery);

            vm.CategoryFilter = "Warnings";
            vm.FilteredMods.Cast<Mod>().Should().ContainSingle().Which.Should().BeSameAs(brokenAircraft);

            vm.CategoryFilter = "Addons / Fixes";
            vm.FilteredMods.Cast<Mod>().Should().ContainSingle().Which.Should().BeSameAs(gsxFix);

            vm.CategoryFilter = "Largest (>1 GB)";
            vm.FilteredMods.Cast<Mod>().Should().ContainSingle().Which.Should().BeSameAs(linkedScenery);

            vm.CategoryFilter = "Aircraft";
            vm.FilteredMods.Cast<Mod>().Should().ContainSingle().Which.Should().BeSameAs(brokenAircraft);

            vm.CategoryFilter = "All";
            vm.SimVersionFilter = "2020";
            vm.FilteredMods.Cast<Mod>().Should().ContainSingle().Which.Should().BeSameAs(conflictedScenery);

            vm.SimVersionFilter = "All";
            vm.SearchQuery = "klm-livery"; // matches RequiredByMods
            vm.FilteredMods.Cast<Mod>().Should().ContainSingle().Which.Should().BeSameAs(brokenAircraft);

            vm.SearchQuery = "EHAM"; // matches AirportCodes
            vm.FilteredMods.Cast<Mod>().Should().ContainSingle().Which.Should().BeSameAs(linkedScenery);

            vm.SearchQuery = "";
            vm.GroupByMode = "Type";
            vm.GroupConflicts.Should().BeFalse();
            vm.FilteredMods.GroupDescriptions.Should().ContainSingle();
            var libTypeGroups = vm.FilteredMods.Groups.Cast<System.Windows.Data.CollectionViewGroup>().Select(g => g.Name?.ToString()).ToList();
            libTypeGroups.Should().ContainInOrder("Aircraft", "Scenery");

            vm.GroupConflicts = true;
            vm.GroupByMode.Should().Be("Conflicts");
            vm.FilteredMods.GroupDescriptions.Should().HaveCount(1);
            vm.GroupConflicts = false;
            vm.GroupByMode.Should().Be("None");
            vm.FilteredMods.GroupDescriptions.Should().BeEmpty();
        }

        [Fact]
        public void FilteredHistory_FiltersByModNameActionIcaoAndTargetPath()
        {
            var db = new MockDatabaseBuilder().SetupDefaults().Object;
            var vm = new InstalledModsViewModel(_targetDir, db, autoLoad: false);

            vm.HistoryEntries.ReplaceAll(new[]
            {
                new ModHistoryEntry { ModName = "flytampa-eham", Action = "Installed", Icao = "EHAM", Category = "scenery", TargetPath = @"D:\Mods\EHAM" },
                new ModHistoryEntry { ModName = "fenix-a320", Action = "Updated", Icao = "", Category = "aircraft", TargetPath = @"D:\Mods\Aircraft\A320" }
            });

            vm.HistorySearchQuery = "EHAM";
            vm.FilteredHistory.Cast<ModHistoryEntry>().Should().ContainSingle().Which.ModName.Should().Be("flytampa-eham");

            vm.HistorySearchQuery = "Updated";
            vm.FilteredHistory.Cast<ModHistoryEntry>().Should().ContainSingle().Which.ModName.Should().Be("fenix-a320");

            vm.HistorySearchQuery = "";
            vm.FilteredHistory.Cast<ModHistoryEntry>().Should().HaveCount(2);
        }

        [Fact]
        public void CommunityLinkerCommands_ToggleBulkTreeAndPresets_WorkEndToEndWithRealJunctions()
        {
            var path1 = CreateInstalledModFolder(@"Scenery\North America\United States\New York\inibuilds-kjfk", "JFK");
            var path2 = CreateInstalledModFolder(@"Scenery\Europe\Switzerland\Zurich\lszh-scenery", "Zurich");

            var db = new MockDatabaseBuilder().SetupDefaults().Object;
            var settings = new SettingsManager(Path.Combine(_tempRoot, "settings.json"));
            settings.Current.TargetPath = _targetDir;
            settings.Current.CommunityPath = _communityDir;

            var organizer = new ModOrganizer(db, settings: settings.Current);
            var vm = new InstalledModsViewModel(_targetDir, db, organizer, settings, autoLoad: false);
            vm.SetCommunityPathForTesting(_communityDir);

            var mod1 = new Mod(path1, "inibuilds-kjfk") { Category = "scenery", AirportCodes = new List<string> { "KJFK" } };
            var mod2 = new Mod(path2, "lszh-scenery") { Category = "scenery", AirportCodes = new List<string> { "LSZH" } };
            vm.InstalledMods.ReplaceAll(new[] { mod1, mod2 });

            var tree = vm.BuildSceneryHierarchy(new List<Mod> { mod1, mod2 }, out var pins);
            vm.SceneryTree = new System.Collections.ObjectModel.ObservableCollection<SceneryTreeNode>(tree);
            vm.MapPins = new System.Collections.ObjectModel.ObservableCollection<MapAirportPin>(pins);

            int linksChangedCount = 0;
            vm.LinksChanged += (_, _) => linksChangedCount++;

            // Single toggle link & unlink
            vm.ToggleModLink(mod1);
            mod1.IsLinked.Should().BeTrue();
            Directory.Exists(Path.Combine(_communityDir, "inibuilds-kjfk")).Should().BeTrue();

            // Save preset with only mod1 active
            vm.NewPresetName = "US Only";
            vm.SaveCurrentAsPreset();
            vm.Presets.Should().Contain(p => p.Name == "US Only");
            vm.SelectedPreset!.Name.Should().Be("US Only");

            // Link all filtered (links mod2 as well)
            vm.LinkAllFiltered();
            mod1.IsLinked.Should().BeTrue();
            mod2.IsLinked.Should().BeTrue();

            // Apply preset "US Only" -> should unlink mod2 and keep mod1 linked
            vm.ApplySelectedPreset();
            mod1.IsLinked.Should().BeTrue();
            mod2.IsLinked.Should().BeFalse();

            // Toggle tree root node (North America) -> unlinks mod1; toggle again -> re-links mod1
            var naNode = vm.SceneryTree.First(n => n.Title == "North America");
            vm.ToggleTreeNodeLink(naNode);
            mod1.IsLinked.Should().BeFalse();
            naNode.IsLinkedState.Should().Be(false);

            vm.ToggleTreeNodeLink(naNode);
            mod1.IsLinked.Should().BeTrue();
            naNode.IsLinkedState.Should().Be(true);

            // LinkSelected / UnlinkSelected
            vm.LinkSelected(new List<Mod> { mod1, mod2 });
            mod2.IsLinked.Should().BeTrue();
            vm.UnlinkSelected(new List<Mod> { mod2 });
            mod2.IsLinked.Should().BeFalse();

            // UnlinkAllFiltered
            vm.UnlinkAllFiltered();
            mod1.IsLinked.Should().BeFalse();
            mod2.IsLinked.Should().BeFalse();

            // CleanBrokenLinks (0 broken)
            vm.CleanBrokenLinks();
            vm.StatsText.Should().Contain("0 broken links");

            // Delete preset
            vm.DeleteSelectedPreset();
            vm.Presets.Should().NotContain(p => p.Name == "US Only");

            linksChangedCount.Should().BeGreaterThanOrEqualTo(7);
        }

        [Fact]
        public async Task ToggleIgnoreIcaoConflict_AndRebuildLayout_UpdateModAndStats()
        {
            var modPath = CreateInstalledModFolder(@"Scenery\KJFK\kjfk-main", "JFK Main");
            var fixPath = CreateInstalledModFolder(@"Scenery\KJFK\kjfk-gsx", "JFK GSX");
            File.WriteAllText(Path.Combine(fixPath, "data.bgl"), "bgl-bytes");

            var db = new MockDatabaseBuilder().SetupDefaults().Object;
            var organizer = new ModOrganizer(db);
            var vm = new InstalledModsViewModel(_targetDir, db, organizer, autoLoad: false);

            var mainMod = new Mod(modPath, "kjfk-main") { Category = "scenery", AirportCodes = new List<string> { "KJFK" } };
            var fixMod = new Mod(fixPath, "kjfk-gsx") { Category = "scenery", AirportCodes = new List<string> { "KJFK" }, HasLayoutIssue = true };
            fixMod.Warnings.Add("Layout issue: missing layout.json");
            vm.InstalledMods.ReplaceAll(new[] { mainMod, fixMod });

            // Mark fixMod as Addon/Fix -> clears ICAO conflict
            vm.ToggleIgnoreIcaoConflict(fixMod);
            fixMod.IgnoreIcaoConflict.Should().BeTrue();
            fixMod.IsConflict.Should().BeFalse();
            mainMod.IsConflict.Should().BeFalse();

            // Toggle back -> re-enables conflict detection
            vm.ToggleIgnoreIcaoConflict(fixMod);
            fixMod.IgnoreIcaoConflict.Should().BeFalse();
            fixMod.IsConflict.Should().BeTrue();

            // Rebuild layout.json
            await vm.RebuildLayoutAsync(fixMod);
            fixMod.HasLayoutIssue.Should().BeFalse();
            fixMod.HasWarnings.Should().BeFalse();
            vm.StatsText.Should().Contain("Rebuilt layout.json");
        }

        [Fact]
        public void BuildSceneryHierarchy_MergesMultiModPinAndRespectsMoqDatabaseAndSettings()
        {
            var dbMock = new Mock<IModDatabase>();
            dbMock.Setup(d => d.FindAirport("KJFK")).Returns(new Airport
            {
                Ident = "KJFK",
                Icao = "KJFK",
                Name = "John F Kennedy Intl",
                Continent = "NA",
                CountryCode = "US",
                RegionCode = "US-NY",
                Latitude = 40.6413,
                Longitude = -73.7781
            });
            dbMock.Setup(d => d.GetContinentName("NA")).Returns("North America");
            dbMock.Setup(d => d.GetCountryName("US")).Returns("United States");
            dbMock.Setup(d => d.GetRegionName("US-NY")).Returns("New York");

            var settings = new SettingsManager(Path.Combine(_tempRoot, "s.json"));
            settings.Current.SceneryRegionMode = "None"; // Flat Country-only tree!
            var organizer = new ModOrganizer(dbMock.Object, settings: settings.Current);
            var vm = new InstalledModsViewModel(_targetDir, dbMock.Object, organizer, settings, autoLoad: false);

            var fixFirst = new Mod(Path.Combine(_targetDir, "kjfk-fix"), "kjfk-fix")
            {
                Category = "scenery",
                IgnoreIcaoConflict = true,
                AirportCodes = new List<string> { "KJFK" },
                ThumbnailPath = ""
            };
            var primarySecond = new Mod(Path.Combine(_targetDir, "kjfk-main"), "kjfk-main")
            {
                Category = "scenery",
                IgnoreIcaoConflict = false,
                AirportCodes = new List<string> { "KJFK" },
                ThumbnailPath = @"C:\thumb\jfk.jpg"
            };

            var tree = vm.BuildSceneryHierarchy(new List<Mod> { fixFirst, primarySecond }, out var pins);

            pins.Should().ContainSingle();
            pins[0].IsMultiMod.Should().BeTrue();
            pins[0].AddonCount.Should().Be(2);
            pins[0].Mod.Should().BeSameAs(primarySecond, "primary non-fix scenery should be preferred as lead pin mod");
            pins[0].ThumbnailPath.Should().Be(@"C:\thumb\jfk.jpg");
            pins[0].PinLabel.Should().Be("KJFK (2)");

            // With SceneryRegionMode = None, country node directly contains the 2 airport leaves (no State/Region node!)
            var countryNode = tree[0].Children[0];
            countryNode.Title.Should().Be("United States");
            countryNode.Children.Should().HaveCount(2);
            countryNode.Children.All(c => c.Mod != null).Should().BeTrue();

            dbMock.Verify(d => d.FindAirport("KJFK"), Times.AtLeastOnce);
            dbMock.Verify(d => d.GetCountryName("US"), Times.AtLeastOnce);
        }

        [Fact]
        public void UpdateSelection_AndStorageBreakdown_ComputeSizesAndManualAvailability()
        {
            var db = new MockDatabaseBuilder().SetupDefaults().Object;
            var vm = new InstalledModsViewModel(_targetDir, db, autoLoad: false);

            var modWithManual = new Mod(Path.Combine(_targetDir, "a320"), "a320")
            {
                Category = "aircraft",
                TotalPackageSizeBytes = 2L * 1024 * 1024 * 1024
            };
            modWithManual.CompanionFiles.Add(@"C:\docs\manual.pdf");
            var smallUtility = new Mod(Path.Combine(_targetDir, "util"), "util")
            {
                Category = "utility",
                TotalPackageSizeBytes = 512L * 1024 * 1024
            };

            vm.InstalledMods.ReplaceAll(new[] { modWithManual, smallUtility });
            vm.UpdateSelection(new List<Mod> { modWithManual });
            vm.SelectedMod.Should().BeSameAs(modWithManual);
            vm.HasSelectedMod.Should().BeTrue();
            vm.CanOpenSelectedManual.Should().BeTrue();

            vm.UpdateStorageBreakdown();
            vm.StorageBreakdown.Should().HaveCount(2);
            vm.StorageBreakdown[0].CategoryLabel.Should().Be("Aircraft");
            vm.StorageBreakdown[0].FormattedSize.Should().Be("2.00 GB");
            vm.StorageBreakdown[1].FormattedSize.Should().Be("512.0 MB");
            vm.StorageBreakdown[0].PercentDisplay.Should().Be("80.0%");
            vm.TopLargestMods.First().Should().BeSameAs(modWithManual);
        }
    }
}
