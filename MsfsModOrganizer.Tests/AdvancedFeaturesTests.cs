using System.Collections.Generic;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using FluentAssertions;
using Moq;
using MsfsModOrganizer.Models;
using MsfsModOrganizer.Services;
using MsfsModOrganizer.Tests.Mocks;
using Xunit;

namespace MsfsModOrganizer.Tests
{
    public class AdvancedFeaturesTests
    {
        private readonly MockFileSystem _fileSystem;
        private readonly Mock<IModDatabase> _dbMock;
        private readonly ModOrganizer _organizer;
        private const string SourceRoot = @"C:\msfs_source";
        private const string TargetRoot = @"C:\msfs_organized";

        public AdvancedFeaturesTests()
        {
            _fileSystem = new MockFileSystem();
            _fileSystem.Directory.CreateDirectory(SourceRoot);
            _fileSystem.Directory.CreateDirectory(TargetRoot);

            _dbMock = new MockDatabaseBuilder().SetupDefaults().Mock;
            _organizer = new ModOrganizer(_dbMock.Object, _fileSystem, new AppSettings { IncludeCompanionFiles = true });
        }

        [Fact]
        public void ExecuteMove_SingleModInWrapper_BundlesManualPdfAndCleansUpWrapper()
        {
            // Arrange: typical archive wrapper containing manual.pdf + README.txt next to the inner MSFS package folder
            var wrapperDir = _fileSystem.Path.Combine(SourceRoot, "kodiak-2.1.7-UPDATE");
            _fileSystem.Directory.CreateDirectory(wrapperDir);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(wrapperDir, "manual.pdf"), "PDF CONTENT");
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(wrapperDir, "README.txt"), "README CONTENT");

            var modDir = _fileSystem.Path.Combine(wrapperDir, "sws-aircraft-kodiak-wheels");
            _fileSystem.Directory.CreateDirectory(modDir);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(modDir, "manifest.json"),
                "{\"content_type\": \"AIRCRAFT\", \"manufacturer\": \"Daher\", \"builder\": \"Microsoft Flight Simulator 2024\", \"package_version\": \"2.1.7\"}");

            // Loose file in SourceRoot must NEVER be swept into the mod
            var looseRootFile = _fileSystem.Path.Combine(SourceRoot, "my_unrelated_notes.pdf");
            _fileSystem.File.WriteAllText(looseRootFile, "KEEP IN ROOT");

            var mods = _organizer.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false);
            mods.Should().ContainSingle();
            var mod = mods[0];
            mod.SimVersion.Should().Be("2024");
            mod.CompanionFiles.Should().HaveCount(2);

            // Act
            int moved = _organizer.ExecuteMove(mods, SourceRoot, targetBasePath: TargetRoot);

            // Assert
            moved.Should().Be(1);
            _fileSystem.File.Exists(_fileSystem.Path.Combine(mod.TargetPath, "manual.pdf")).Should().BeTrue("manual.pdf from wrapper should be bundled into installed mod");
            _fileSystem.File.Exists(_fileSystem.Path.Combine(mod.TargetPath, "README.txt")).Should().BeTrue("README.txt from wrapper should be bundled into installed mod");
            _fileSystem.Directory.Exists(wrapperDir).Should().BeFalse("now-empty wrapper directory should be cleaned up");
            _fileSystem.File.Exists(looseRootFile).Should().BeTrue("unrelated loose files in SourceRoot must never be moved");
        }

        [Fact]
        public void ExecuteMove_MultiModWrapperPack_CopiesSharedManualToEachModAndCleansUpAfterLast()
        {
            var packDir = _fileSystem.Path.Combine(SourceRoot, "Livery_MegaPack");
            _fileSystem.Directory.CreateDirectory(packDir);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(packDir, "manual.pdf"), "SHARED PACK MANUAL");

            var liv1 = _fileSystem.Path.Combine(packDir, "livery-one");
            _fileSystem.Directory.CreateDirectory(liv1);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(liv1, "manifest.json"), "{\"content_type\": \"LIVERY\"}");

            var liv2 = _fileSystem.Path.Combine(packDir, "livery-two");
            _fileSystem.Directory.CreateDirectory(liv2);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(liv2, "manifest.json"), "{\"content_type\": \"LIVERY\"}");

            var mods = _organizer.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false);
            mods.Should().HaveCount(2);

            int moved = _organizer.ExecuteMove(mods, SourceRoot, targetBasePath: TargetRoot);

            moved.Should().Be(2);
            _fileSystem.File.Exists(_fileSystem.Path.Combine(mods[0].TargetPath, "manual.pdf")).Should().BeTrue();
            _fileSystem.File.Exists(_fileSystem.Path.Combine(mods[1].TargetPath, "manual.pdf")).Should().BeTrue();
            _fileSystem.Directory.Exists(packDir).Should().BeFalse("pack wrapper should be cleaned up once all mods inside are moved");
        }

        [Fact]
        public void ScanAndAnalyze_MissingCommunityDependency_FlagsWarningWhileIgnoringAsoboCore()
        {
            var modDir = _fileSystem.Path.Combine(SourceRoot, "eddf-scenery");
            _fileSystem.Directory.CreateDirectory(modDir);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(modDir, "manifest.json"),
                "{\"content_type\": \"SCENERY\", \"title\": \"EDDF\", \"dependencies\": [{\"name\": \"fs-base-scenery\"}, {\"name\": \"totof-library\"}]}");

            var mods = _organizer.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false);

            mods[0].MissingDependencies.Should().ContainSingle().Which.Should().Be("totof-library");
            mods[0].Warnings.Should().Contain(w => w.Contains("totof-library"));

            // Install totof-library in Target and re-check -> warning disappears!
            var libDir = _fileSystem.Path.Combine(TargetRoot, @"Scenery\Libraries\totof-library");
            _fileSystem.Directory.CreateDirectory(libDir);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(libDir, "manifest.json"), "{}");

            _organizer.ReCheckConflicts(mods, TargetRoot);

            mods[0].MissingDependencies.Should().BeEmpty();
            mods[0].Warnings.Should().NotContain(w => w.Contains("totof-library"));
        }

        [Fact]
        public void LayoutGenerator_ValidatesAndRegeneratesExcludingManuals()
        {
            var modDir = _fileSystem.Path.Combine(SourceRoot, "broken-layout-aircraft");
            var panelDir = _fileSystem.Path.Combine(modDir, "SimObjects", "Airplanes", "PlaneA", "panel");
            _fileSystem.Directory.CreateDirectory(panelDir);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(modDir, "manifest.json"), "{\"content_type\": \"AIRCRAFT\"}");
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(modDir, "manual.pdf"), "PDF DOC");
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(panelDir, "panel.cfg"), "[VCockpit01]");

            // Initially missing layout.json when SimObjects exists -> flagged!
            var (validBefore, _) = LayoutGenerator.ValidateLayout(modDir, _fileSystem);
            validBefore.Should().BeFalse();

            // Regenerate layout.json
            int indexed = LayoutGenerator.RegenerateLayout(modDir, _fileSystem);
            indexed.Should().Be(1, "only panel.cfg should be indexed; manifest.json, layout.json, and manual.pdf are excluded");

            var layoutJson = _fileSystem.File.ReadAllText(_fileSystem.Path.Combine(modDir, "layout.json"));
            layoutJson.Should().Contain("SimObjects/Airplanes/PlaneA/panel/panel.cfg");
            layoutJson.Should().NotContain("manual.pdf");

            var (validAfter, _) = LayoutGenerator.ValidateLayout(modDir, _fileSystem);
            validAfter.Should().BeTrue();
        }

        [Fact]
        public void UndoLastMove_RestoresMovedModsBackToSource()
        {
            var modDir = _fileSystem.Path.Combine(SourceRoot, "undo-test-mod");
            _fileSystem.Directory.CreateDirectory(modDir);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(modDir, "manifest.json"), "{}");

            var mods = _organizer.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false);
            var targetPath = mods[0].TargetPath;

            _organizer.ExecuteMove(mods, SourceRoot, targetBasePath: TargetRoot).Should().Be(1);
            _organizer.CanUndoLastMove.Should().BeTrue();
            _fileSystem.Directory.Exists(modDir).Should().BeFalse();
            _fileSystem.Directory.Exists(targetPath).Should().BeTrue();

            int restored = _organizer.UndoLastMove(TargetRoot);

            restored.Should().Be(1);
            _organizer.CanUndoLastMove.Should().BeFalse();
            _fileSystem.Directory.Exists(modDir).Should().BeTrue();
            _fileSystem.Directory.Exists(targetPath).Should().BeFalse();
        }

        [Fact]
        public void SettingsManager_EncryptsPasswordsOnDiskWithDpapi()
        {
            var configPath = @"C:\config\settings_v3.json";
            var mgr = new SettingsManager(configPath, _fileSystem);
            mgr.Current.DefaultPassword = "SuperSecretArchivePassword!";
            mgr.Current.SourcePath = @"D:\Downloads\FS24";
            mgr.Save();

            // Raw JSON on disk must NOT contain the plaintext password
            var rawJson = _fileSystem.File.ReadAllText(configPath);
            rawJson.Should().NotContain("SuperSecretArchivePassword!");
            rawJson.Should().Contain("dpapi:");

            // Reloading decrypts transparently
            var reloaded = new SettingsManager(configPath, _fileSystem);
            reloaded.Current.DefaultPassword.Should().Be("SuperSecretArchivePassword!");
            reloaded.Current.SourcePath.Should().Be(@"D:\Downloads\FS24");
        }

        [Fact]
        public void IgnoreIcaoConflict_SceneryFix_ClearsAirportConflictWhilePreservingUpdates()
        {
            // Arrange: main airport + GSX/elevation fix already in Target sharing KJFK
            var mainAp = _fileSystem.Path.Combine(TargetRoot, @"Scenery\North America\United States\New York\inibuilds-kjfk");
            _fileSystem.Directory.CreateDirectory(_fileSystem.Path.Combine(mainAp, "ContentInfo", "inibuilds-kjfk"));
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(mainAp, "manifest.json"), "{\"content_type\": \"SCENERY\", \"title\": \"KJFK\", \"package_version\": \"1.0.0\"}");
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(mainAp, "ContentInfo", "inibuilds-kjfk", "ContentHistory.json"),
                "{\"items\": [{\"type\": \"Airport\", \"content\": \"KJFK\"}]}");

            var fixDir = _fileSystem.Path.Combine(TargetRoot, @"Scenery\North America\United States\New York\kjfk-gsx-fix");
            _fileSystem.Directory.CreateDirectory(_fileSystem.Path.Combine(fixDir, "ContentInfo", "kjfk-gsx-fix"));
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(fixDir, "manifest.json"), "{\"content_type\": \"SCENERY\", \"title\": \"KJFK GSX Fix\", \"package_version\": \"1.0.0\"}");
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(fixDir, "ContentInfo", "kjfk-gsx-fix", "ContentHistory.json"),
                "{\"items\": [{\"type\": \"Airport\", \"content\": \"KJFK\"}]}");

            var detector = new ConflictDetector(_dbMock.Object);
            var installedBefore = _organizer.InstalledCache.GetInstalledMods(TargetRoot, _dbMock.Object, _organizer.Overrides);
            detector.DetectConflicts(installedBefore);
            installedBefore.Should().AllSatisfy(m => m.IsConflict.Should().BeTrue("before marking as addon/fix, both KJFK packages collide"));

            // Act: mark kjfk-gsx-fix as Scenery Addon / Fix (Ignore ICAO Conflict)
            var fixMod = installedBefore.Single(m => m.Name == "kjfk-gsx-fix");
            _organizer.SetIgnoreIcaoConflict(new[] { fixMod }, ignore: true);

            var installedAfter = _organizer.InstalledCache.GetInstalledMods(TargetRoot, _dbMock.Object, _organizer.Overrides);
            detector.DetectConflicts(installedAfter);

            // Assert: neither kjfk-gsx-fix NOR inibuilds-kjfk shows a conflict anymore!
            installedAfter.Should().AllSatisfy(m => m.IsConflict.Should().BeFalse("marking the fix ignores benign ICAO overlap for both packages"));

            // Yet an incoming update to kjfk-gsx-fix (v2.0.0) in Source IS still detected as an Update!
            var fixUpdateSrc = _fileSystem.Path.Combine(SourceRoot, "kjfk-gsx-fix");
            _fileSystem.Directory.CreateDirectory(fixUpdateSrc);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(fixUpdateSrc, "manifest.json"), "{\"content_type\": \"SCENERY\", \"title\": \"KJFK GSX Fix\", \"package_version\": \"2.0.0\"}");

            var scanned = _organizer.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false);
            scanned.Should().ContainSingle().Which.IsUpdate.Should().BeTrue("folder-name version updates still work for ignored-ICAO fixes");
        }

        [Fact]
        public void InstalledModsCache_PersistsToDiskAndEstimatesSizeFromLayoutJson()
        {
            var cacheFile = @"C:\cache\installed_cache.json";
            var cache = new InstalledModsCache(_fileSystem, cacheFile);

            var modDir = _fileSystem.Path.Combine(TargetRoot, @"Aircraft\Cessna\my-c172");
            _fileSystem.Directory.CreateDirectory(modDir);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(modDir, "manifest.json"), "{\"content_type\": \"AIRCRAFT\", \"title\": \"C172\"}");
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(modDir, "layout.json"),
                "{\"content\": [{\"path\": \"a.bin\", \"size\": 1048576, \"date\": 132539328000000000}, {\"path\": \"b.bin\", \"size\": 2097152, \"date\": 132539328000000000}]}");
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(modDir, "a.bin"), "x");
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(modDir, "b.bin"), "y");

            var overrides = new OverrideManager(@"C:\cache\ov.json", _fileSystem);
            var firstLoad = cache.GetInstalledMods(TargetRoot, _dbMock.Object, overrides);

            firstLoad.Should().ContainSingle();
            firstLoad[0].TotalPackageSizeBytes.Should().Be(3145728L, "fast size sum should read byte sizes directly from layout.json");
            _fileSystem.File.Exists(cacheFile).Should().BeTrue();

            // Second warm call returns from in-memory cache cleanly
            var secondLoad = cache.GetInstalledMods(TargetRoot, _dbMock.Object, overrides);
            secondLoad.Should().ContainSingle().Which.Name.Should().Be("my-c172");
        }

        [Fact]
        public void ConflictDetector_TransitiveMultiIcaoOverlaps_AssignsSharedConnectedGroupKey()
        {
            // Mod A overlaps Mod B on EHRD, and Mod B overlaps Mod C on EHLE -> all 3 form one connected cluster!
            var modA = new Mod("a", "z-nl-west") { AirportCodes = new List<string> { "EHAM", "EHRD" } };
            var modB = new Mod("b", "m-nl-central") { AirportCodes = new List<string> { "EHRD", "EHLE" } };
            var modC = new Mod("c", "a-lelystad") { AirportCodes = new List<string> { "EHLE" } };

            // Separate unrelated KJFK conflict cluster
            var modD = new Mod("d", "x-kjfk-1") { AirportCodes = new List<string> { "KJFK" } };
            var modE = new Mod("e", "b-kjfk-2") { AirportCodes = new List<string> { "KJFK" } };

            var detector = new ConflictDetector(_dbMock.Object);
            var (mods, _) = detector.DetectConflicts(new List<Mod> { modA, modD, modB, modE, modC });

            modA.ConflictGroupKey.Should().Be("EHAM / EHLE / EHRD");
            modB.ConflictGroupKey.Should().Be("EHAM / EHLE / EHRD");
            modC.ConflictGroupKey.Should().Be("EHAM / EHLE / EHRD");

            modD.ConflictGroupKey.Should().Be("KJFK");
            modE.ConflictGroupKey.Should().Be("KJFK");

            // Sorting by ConflictGroupKey keeps each overlapping cluster contiguous despite A..Z folder names
            var sortedNames = mods
                .OrderBy(m => m.ConflictGroupKey)
                .ThenBy(m => m.Name)
                .Select(m => m.Name)
                .ToList();

            sortedNames.Should().Equal("a-lelystad", "m-nl-central", "z-nl-west", "b-kjfk-2", "x-kjfk-1");
        }

        [Fact]
        public void SlippyMapMercatorProjection_MapsEquatorAndPrimeMeridianToCenter()
        {
            var (nx, ny) = Controls.SlippyMapControl.LatLonToMercator(0.0, 0.0);
            nx.Should().BeApproximately(0.5, 0.0001);
            ny.Should().BeApproximately(0.5, 0.0001);
        }

        [Fact]
        public void SlippyMapTileProviders_UseKeylessOsmAndEsriEndpointsAndDarkShader()
        {
            var osmDarkUrl = Controls.SlippyMapControl.BuildTileUrl("OsmDark", 10, 512, 340);
            var osmLightUrl = Controls.SlippyMapControl.BuildTileUrl("OSM", 10, 512, 340);
            var esriTopoUrl = Controls.SlippyMapControl.BuildTileUrl("EsriTopo", 10, 512, 340);

            osmDarkUrl.Should().Be("https://tile.openstreetmap.org/10/512/340.png");
            osmLightUrl.Should().Be("https://tile.openstreetmap.org/10/512/340.png");
            esriTopoUrl.Should().Be("https://services.arcgisonline.com/ArcGIS/rest/services/World_Topo_Map/MapServer/tile/10/340/512");

            // Verify dark aviation shader converts OSM water blue (#aad3df -> R=170, G=211, B=223) to deep aviation navy and freezes output
            byte[] samplePixels =
            {
                223, 211, 170, 255, // Pixel 0: OSM ocean blue (BGRA)
                242, 239, 233, 255  // Pixel 1: OSM light land (BGRA)
            };
            var srcBmp = System.Windows.Media.Imaging.BitmapSource.Create(
                2, 1, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, samplePixels, 8);

            var shaded = Controls.SlippyMapControl.ApplyDarkAviationShader(srcBmp);
            shaded.IsFrozen.Should().BeTrue();

            byte[] outPixels = new byte[8];
            shaded.CopyPixels(outPixels, 8, 0);

            // Pixel 0 -> deep navy (R=14, G=25, B=45)
            outPixels[0].Should().Be(45);
            outPixels[1].Should().Be(25);
            outPixels[2].Should().Be(14);

            // Pixel 1 -> dark slate land (luminance inverted from bright cream to dark slate)
            outPixels[2].Should().BeLessThan(60);
        }

        [Fact]
        public void BuildSceneryHierarchy_MultipleModsAtSameAirport_AggregatesIntoSingleMultiAddonPin()
        {
            var vm = new ViewModels.InstalledModsViewModel(@"C:\nonexistent_test_target", _dbMock.Object, _organizer);

            var fixMod = new Mod(@"C:\tgt\kjfk-gsx-profile", "kjfk-gsx-profile")
            {
                Category = "scenery",
                PackageVersion = "1.0.2",
                IgnoreIcaoConflict = true,
                AirportCodes = new List<string> { "KJFK" }
            };
            var mainMod = new Mod(@"C:\tgt\inibuilds-airport-kjfk", "inibuilds-airport-kjfk")
            {
                Category = "scenery",
                PackageVersion = "2.1.0",
                Creator = "iniBuilds",
                ThumbnailPath = @"C:\tgt\inibuilds-airport-kjfk\ContentInfo\Thumbnail.jpg",
                AirportCodes = new List<string> { "KJFK" }
            };

            vm.BuildSceneryHierarchy(new List<Mod> { fixMod, mainMod }, out var pins);

            pins.Should().ContainSingle("multiple addons at the same airport must be grouped into a single multi-addon pin");
            var pin = pins[0];
            pin.Icao.Should().Be("KJFK");
            pin.IsMultiMod.Should().BeTrue();
            pin.AddonCount.Should().Be(2);
            pin.PinLabel.Should().Be("KJFK (2)");
            pin.Mods.Should().HaveCount(2);
            pin.Mod.Should().BeSameAs(mainMod, "primary scenery should lead ahead of ignored-ICAO fixes");
            pin.ThumbnailPath.Should().Be(mainMod.ThumbnailPath);
        }

        [Fact]
        public void EnsureThumbnailResolved_FindsAircraftTextureAndPresetThumbnailsWhenContentInfoMissing()
        {
            var acDir = _fileSystem.Path.Combine(TargetRoot, @"Aircraft\PMDG\pmdg-aircraft-738");
            var texDir = _fileSystem.Path.Combine(acDir, "SimObjects", "Airplanes", "PMDG 737-800", "texture.pmdg");
            _fileSystem.Directory.CreateDirectory(texDir);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(acDir, "manifest.json"), "{\"content_type\": \"AIRCRAFT\", \"title\": \"PMDG 737-800\"}");
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(texDir, "thumbnail_small.jpg"), "SMALL");
            var fullThumb = _fileSystem.Path.Combine(texDir, "thumbnail.jpg");
            _fileSystem.File.WriteAllText(fullThumb, "FULL");

            var mod = new Mod(acDir, "pmdg-aircraft-738");
            mod.EnsureThumbnailResolved(_fileSystem);

            mod.HasThumbnail.Should().BeTrue();
            mod.ThumbnailPath.Should().Be(fullThumb, "full-resolution thumbnail.jpg should be preferred over thumbnail_small.jpg");
        }

        [Fact]
        public void MsfsLauncher_AutoDetectsMsStoreAndSteamInstallations()
        {
            var localAppData = @"C:\Users\Pilot\AppData\Local";
            var appData = @"C:\Users\Pilot\AppData\Roaming";
            var steamApps = @"D:\SteamLibrary\steamapps";

            _fileSystem.Directory.CreateDirectory(_fileSystem.Path.Combine(localAppData, "Packages", MsfsLauncher.Msfs2024StorePackage));
            _fileSystem.Directory.CreateDirectory(steamApps);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(steamApps, $"appmanifest_{MsfsLauncher.Msfs2020SteamAppId}.acf"), "\"AppState\" {}");

            var detected = MsfsLauncher.DetectInstallations(_fileSystem, localAppData, appData, new[] { steamApps });

            detected.Should().HaveCount(2);
            detected[0].SimVersion.Should().Be("2024");
            detected[0].Platform.Should().Be("MS Store");
            detected[0].LaunchTarget.Should().Be($"shell:AppsFolder\\{MsfsLauncher.Msfs2024StorePackage}!App");

            detected[1].SimVersion.Should().Be("2020");
            detected[1].Platform.Should().Be("Steam");
            detected[1].LaunchTarget.Should().Be($"steam://rungameid/{MsfsLauncher.Msfs2020SteamAppId}");

            MsfsLauncher.DescribeLaunchTarget(detected[0].LaunchTarget).Should().Be("MSFS 2024 (MS Store / Xbox)");
            MsfsLauncher.DescribeLaunchTarget(detected[1].LaunchTarget).Should().Be("MSFS 2020 (Steam)");
        }

        [Fact]
        public void PopulateReverseDependencies_TracksDeclaredManifestConsumers()
        {
            var usedLib = new Mod(@"C:\tgt\totof-library", "totof-library") { Category = "library" };
            var unreferencedLib = new Mod(@"C:\tgt\other-lib", "other-lib") { Category = "library" };
            var ap1 = new Mod(@"C:\tgt\eddf", "eddf-airport") { Category = "scenery" };
            ap1.Dependencies.Add("totof-library");
            var ap2 = new Mod(@"C:\tgt\lfpg", "lfpg-airport") { Category = "scenery" };
            ap2.Dependencies.Add("TOTOF-LIBRARY"); // case-insensitive

            ModOrganizer.PopulateReverseDependencies(new[] { usedLib, unreferencedLib, ap1, ap2 });

            usedLib.HasRequiredByMods.Should().BeTrue();
            usedLib.RequiredByMods.Should().Equal("eddf-airport", "lfpg-airport");
            usedLib.RequiredByCountLabel.Should().Be("2");

            unreferencedLib.HasRequiredByMods.Should().BeFalse();
            unreferencedLib.RequiredByCountLabel.Should().BeEmpty("libraries without manifest.json references should not be falsely labeled as unused");
        }

        [Fact]
        public void ExecuteMoveAndUndo_RecordsPersistentHistoryLogEntries()
        {
            var modDir = _fileSystem.Path.Combine(SourceRoot, "history-test-mod");
            _fileSystem.Directory.CreateDirectory(modDir);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(modDir, "manifest.json"),
                "{\"content_type\": \"AIRCRAFT\", \"package_version\": \"1.2.3\"}");

            var mods = _organizer.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false);
            _organizer.ExecuteMove(mods, SourceRoot, targetBasePath: TargetRoot).Should().Be(1);

            var afterMove = _organizer.HistoryLog.GetEntries();
            afterMove.Should().Contain(e => e.ModName == "history-test-mod" && e.Action == "Install" && e.VersionInfo == "v1.2.3");

            _organizer.UndoLastMove(TargetRoot).Should().Be(1);
            var afterUndo = _organizer.HistoryLog.GetEntries();
            afterUndo.Should().Contain(e => e.ModName == "history-test-mod" && e.Action == "Undo");
        }

        [Fact]
        public void SceneryCacheCleaner_DiscoversAndDeletesOnlyDatIndexFiles()
        {
            var localAppData = @"C:\Users\Pilot\AppData\Local";
            var appData = @"C:\Users\Pilot\AppData\Roaming";

            var storeIndexDir = _fileSystem.Path.Combine(localAppData, "Packages", MsfsLauncher.Msfs2024StorePackage, "LocalCache", "SceneryIndexes");
            var steamIndexDir = _fileSystem.Path.Combine(appData, "Microsoft Flight Simulator", "SceneryIndexes");
            _fileSystem.Directory.CreateDirectory(storeIndexDir);
            _fileSystem.Directory.CreateDirectory(steamIndexDir);

            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(storeIndexDir, "kjfk.dat"), "INDEX_DATA_1");
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(storeIndexDir, "eham.dat"), "INDEX_DATA_2");
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(storeIndexDir, "keep_me.txt"), "DO_NOT_DELETE");
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(steamIndexDir, "egll.dat"), "INDEX_DATA_3");

            var discovered = SceneryCacheCleaner.DiscoverSceneryIndexFolders(_fileSystem, localAppData, appData);
            discovered.Should().HaveCount(2);
            discovered.Sum(d => d.IndexFileCount).Should().Be(3);

            var (deleted, freed) = SceneryCacheCleaner.ClearSceneryIndexes(discovered, _fileSystem);
            deleted.Should().Be(3);
            freed.Should().BeGreaterThan(0);
            _fileSystem.File.Exists(_fileSystem.Path.Combine(storeIndexDir, "kjfk.dat")).Should().BeFalse();
            _fileSystem.File.Exists(_fileSystem.Path.Combine(storeIndexDir, "keep_me.txt")).Should().BeTrue("non-.dat files must never be deleted");
        }

        [Fact]
        public void ModListExporter_ExportsValidCsvAndMarkdownReports()
        {
            var modA = new Mod(@"C:\tgt\kjfk", "inibuilds-kjfk")
            {
                Title = "KJFK, New York \"Intl\"",
                SimVersion = "2024",
                PackageVersion = "2.1.0",
                Category = "scenery",
                Creator = "iniBuilds",
                TotalPackageSizeBytes = 2L * 1024 * 1024 * 1024,
                AirportCodes = new List<string> { "KJFK" }
            };

            var csvPath = @"C:\exports\addons.csv";
            var mdPath = @"C:\exports\addons.md";

            ModListExporter.ExportToCsv(new[] { modA }, csvPath, _fileSystem).Should().Be(1);
            ModListExporter.ExportToMarkdown(new[] { modA }, mdPath, _fileSystem).Should().Be(1);

            var csvText = _fileSystem.File.ReadAllText(csvPath);
            csvText.Should().Contain("\"KJFK, New York \"\"Intl\"\"\"");
            csvText.Should().Contain("2.00 GB");

            var mdText = _fileSystem.File.ReadAllText(mdPath);
            mdText.Should().Contain("# HangarSort — Installed Addons Report");
            mdText.Should().Contain("| inibuilds-kjfk | 2024 | 2.1.0 | scenery | KJFK | iniBuilds | 2.00 GB |");
        }

        [Fact]
        public void CommunityLinker_DetectsCommunityFromUserCfgOpt_AndManagesPresets()
        {
            var localAppData = @"C:\Users\Pilot\AppData\Local";
            var userCfg = _fileSystem.Path.Combine(localAppData, "Packages", MsfsLauncher.Msfs2024StorePackage, "LocalCache", "UserCfg.opt");
            var communityDir = @"D:\MSFS2024_Packages\Community";
            _fileSystem.Directory.CreateDirectory(_fileSystem.Path.GetDirectoryName(userCfg)!);
            _fileSystem.Directory.CreateDirectory(communityDir);
            _fileSystem.File.WriteAllText(userCfg, "Version 66\nInstalledPackagesPath \"D:\\MSFS2024_Packages\"\n");

            var detected = CommunityLinker.DetectCommunityFolders(_fileSystem, localAppData, @"C:\Users\Pilot\AppData\Roaming");
            detected.Should().ContainSingle().Which.CommunityPath.Should().Be(communityDir);

            // Test mock linking, preset saving, and preset switching
            var modA = new Mod(@"D:\Addons\airport-a", "airport-a");
            var modB = new Mod(@"D:\Addons\airport-b", "airport-b");
            _fileSystem.Directory.CreateDirectory(modA.Path);
            _fileSystem.Directory.CreateDirectory(modB.Path);

            var linker = new CommunityLinker(_fileSystem, @"C:\config\presets.json");
            linker.LinkMod(modA, communityDir).Success.Should().BeTrue();
            linker.LinkMod(modB, communityDir).Success.Should().BeTrue();

            linker.SavePreset("Only A", new[] { "airport-a" });
            var preset = linker.GetPresets().Should().ContainSingle().Subject;

            var (linked, unlinked, errors) = linker.ApplyPreset(preset, new[] { modA, modB }, communityDir);
            linked.Should().Be(0);
            unlinked.Should().Be(1);
            errors.Should().Be(0);
            modA.IsLinked.Should().BeTrue();
            modB.IsLinked.Should().BeFalse();
        }

        [Fact]
        public void CommunityLinker_RealNtfsDirectoryJunction_CreatesReadsUnlinksSafelyAndProtectsRealFolders()
        {
            string tempRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "HangarSort_JunctionTest_" + System.Guid.NewGuid().ToString("N"));
            string storageDir = System.IO.Path.Combine(tempRoot, "Storage");
            string communityDir = System.IO.Path.Combine(tempRoot, "Community");

            try
            {
                string addonTargetDir = System.IO.Path.Combine(storageDir, "flytampa-eham");
                System.IO.Directory.CreateDirectory(addonTargetDir);
                string manifestPath = System.IO.Path.Combine(addonTargetDir, "manifest.json");
                System.IO.File.WriteAllText(manifestPath, "{\"title\": \"Amsterdam\"}");

                // Real non-link folder directly inside Community (e.g. Fenix / Navigraph) must NEVER be overwritten or deleted
                string realCommunityModDir = System.IO.Path.Combine(communityDir, "fenix-a320");
                System.IO.Directory.CreateDirectory(realCommunityModDir);
                System.IO.File.WriteAllText(System.IO.Path.Combine(realCommunityModDir, "manifest.json"), "{\"title\": \"Fenix\"}");

                var realLinker = new CommunityLinker();
                var ehamMod = new Mod(addonTargetDir, "flytampa-eham");
                var conflictingFenix = new Mod(addonTargetDir, "fenix-a320");

                // 1. Create real NTFS junction without admin elevation
                var (ok, _) = realLinker.LinkMod(ehamMod, communityDir);
                ok.Should().BeTrue();
                ehamMod.IsLinked.Should().BeTrue();

                string junctionPath = System.IO.Path.Combine(communityDir, "flytampa-eham");
                System.IO.File.Exists(System.IO.Path.Combine(junctionPath, "manifest.json")).Should().BeTrue("files should be readable through the NTFS junction");
                realLinker.TryGetLinkTarget(junctionPath).Should().Be(addonTargetDir);

                // 2. RefreshLinkStates recognizes existing NTFS junctions (just like MSFS Addons Linker links)
                ehamMod.IsLinked = false;
                realLinker.RefreshLinkStates(new[] { ehamMod }, communityDir);
                ehamMod.IsLinked.Should().BeTrue();

                // 3. Attempting to link over a real non-junction folder in Community is safely blocked
                string conflictAttemptStorage = System.IO.Path.Combine(storageDir, "fenix-a320");
                System.IO.Directory.CreateDirectory(conflictAttemptStorage);
                conflictingFenix.Path = conflictAttemptStorage;
                realLinker.LinkMod(conflictingFenix, communityDir).Success.Should().BeFalse("real Community folders must never be overwritten");
                System.IO.File.Exists(System.IO.Path.Combine(realCommunityModDir, "manifest.json")).Should().BeTrue();

                // 4. Unlinking removes ONLY the junction reparse point while keeping storage files 100% intact
                realLinker.UnlinkMod(ehamMod, communityDir).Success.Should().BeTrue();
                System.IO.Directory.Exists(junctionPath).Should().BeFalse("junction in Community should be removed");
                System.IO.File.Exists(manifestPath).Should().BeTrue("real addon files in storage must remain completely untouched");
            }
            finally
            {
                if (System.IO.Directory.Exists(tempRoot))
                {
                    System.IO.Directory.Delete(tempRoot, recursive: true);
                }
            }
        }

        [Fact]
        public void AircraftDisplayTag_FormatsReadableAircraftBadgeOnlyForAircraft()
        {
            var singleWordModel = new Mod(@"C:\tgt\fbw-a32nx", "fbw-a32nx")
            {
                Category = "aircraft",
                Manufacturer = "Airbus",
                Title = "A320neo"
            };
            singleWordModel.HasAircraftDisplayTag.Should().BeTrue();
            singleWordModel.AircraftDisplayTag.Should().Be("Airbus A320neo");

            var fullTitleAircraft = new Mod(@"C:\tgt\pmdg-aircraft-738", "pmdg-aircraft-738")
            {
                Category = "aircraft",
                Manufacturer = "Boeing",
                Title = "PMDG 737-800"
            };
            fullTitleAircraft.AircraftDisplayTag.Should().Be("PMDG 737-800");

            var scenery = new Mod(@"C:\tgt\kjfk", "kjfk")
            {
                Category = "scenery",
                Title = "Kennedy Airport"
            };
            scenery.HasAircraftDisplayTag.Should().BeFalse();
        }

        [Fact]
        public void CountryFlag_ResolvesCountryCodeFromDatabaseAndBuildsFlagUrl()
        {
            var jfkDir = _fileSystem.Path.Combine(SourceRoot, "inibuilds-kjfk");
            _fileSystem.Directory.CreateDirectory(_fileSystem.Path.Combine(jfkDir, "ContentInfo", "inibuilds-kjfk"));
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(jfkDir, "manifest.json"), "{\"content_type\": \"SCENERY\", \"title\": \"KJFK\"}");
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(jfkDir, "ContentInfo", "inibuilds-kjfk", "ContentHistory.json"),
                "{\"items\": [{\"type\": \"Airport\", \"content\": \"KJFK\"}]}");

            var mods = _organizer.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false);

            mods.Should().ContainSingle();
            mods[0].CountryCode.Should().Be("US");
            mods[0].CountryName.Should().Be("United States");
            mods[0].IcaoChipToolTip.Should().Be("KJFK — United States");
            CountryFlagAssist.BuildFlagUrl(mods[0].CountryCode).Should().Be("https://flagcdn.com/w40/us.png");

            // Multi-airport regional packs stay compact in list badges while preserving full hover tooltip
            var pack = new Mod(@"C:\tgt\nl-pack", "nl-bush-pack")
            {
                CountryCode = "NL",
                CountryName = "Netherlands",
                AirportCodes = new List<string> { "EHAM", "EHRD", "EHLE", "EHBK", "EHEH" }
            };
            pack.CompactAirportCodeLabel.Should().Be("EHAM +4");
            pack.IcaoChipToolTip.Should().Contain("Netherlands (5 airports)").And.Contain("EHAM, EHRD, EHLE, EHBK, EHEH");
        }

        [Fact]
        public void SceneryRegionMode_ControlsStateSubfoldersGloballyAndPerCountry()
        {
            var settings = new AppSettings
            {
                SceneryRegionMode = "SelectedOnly",
                SceneryRegionCountries = "US, Germany"
            };
            var org = new ModOrganizer(_dbMock.Object, _fileSystem, settings);

            var usAp = _dbMock.Object.FindAirport("KJFK")!;
            var chAp = _dbMock.Object.FindAirport("LSPK")!;

            var usMod = new Mod(@"C:\src\kjfk", "inibuilds-kjfk") { Category = "scenery" };
            var chMod = new Mod(@"C:\src\lspk", "hasenstrick") { Category = "scenery" };

            // SelectedOnly: US gets State folder ("New York"), Switzerland skips Region folder ("Zurich")
            org.GetTargetPath(TargetRoot, usMod, usAp).Should().Be(@"C:\msfs_organized\Scenery\North America\United States\New York\inibuilds-kjfk");
            org.GetTargetPath(TargetRoot, chMod, chAp).Should().Be(@"C:\msfs_organized\Scenery\Europe\Switzerland\hasenstrick");

            // None: even US skips State folder
            settings.SceneryRegionMode = "None";
            org.GetTargetPath(TargetRoot, usMod, usAp).Should().Be(@"C:\msfs_organized\Scenery\North America\United States\inibuilds-kjfk");

            // All: both US and Switzerland use State/Region folders
            settings.SceneryRegionMode = "All";
            org.GetTargetPath(TargetRoot, chMod, chAp).Should().Be(@"C:\msfs_organized\Scenery\Europe\Switzerland\Zurich\hasenstrick");

            // Country entry validation: resolves codes & names, flags typos
            var (valid, invalid) = AppSettings.ValidateCountryEntries("US, Germany, Narnia, XYZ", _dbMock.Object.Countries);
            valid.Should().Equal("US", "DE");
            invalid.Should().Equal("Narnia", "XYZ");
        }

        [Fact]
        public void ReorganizeInstalledSceneries_MovesToNewCountryStateLayoutAndUpdatesCommunityLinks()
        {
            var communityDir = @"C:\msfs_community";
            _fileSystem.Directory.CreateDirectory(communityDir);

            // Start with Switzerland scenery inside old Country/Region ("Europe\Switzerland\Zurich\hasenstrick") and linked in Community
            var oldPath = _fileSystem.Path.Combine(TargetRoot, @"Scenery\Europe\Switzerland\Zurich\hasenstrick");
            _fileSystem.Directory.CreateDirectory(_fileSystem.Path.Combine(oldPath, "ContentInfo", "hasenstrick"));
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(oldPath, "manifest.json"), "{\"content_type\": \"SCENERY\", \"title\": \"Hasenstrick\"}");
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(oldPath, "ContentInfo", "hasenstrick", "ContentHistory.json"),
                "{\"items\": [{\"type\": \"Airport\", \"content\": \"LSPK\"}]}");

            var settings = new AppSettings
            {
                CommunityPath = communityDir,
                SceneryRegionMode = "SelectedOnly",
                SceneryRegionCountries = "US"
            };
            var org = new ModOrganizer(_dbMock.Object, _fileSystem, settings);

            // Link at old path first
            org.Linker.LinkMod(new Mod(oldPath, "hasenstrick"), communityDir).Success.Should().BeTrue();

            var plan = org.PlanInstalledSceneryReorganization(TargetRoot);
            plan.Should().ContainSingle();
            var expectedNewPath = _fileSystem.Path.Combine(TargetRoot, @"Scenery\Europe\Switzerland\hasenstrick");
            plan[0].NewTargetPath.Should().Be(expectedNewPath);

            var (moved, relinked) = org.ReorganizeInstalledSceneries(TargetRoot, plan);

            moved.Should().Be(1);
            relinked.Should().Be(1);
            _fileSystem.Directory.Exists(expectedNewPath).Should().BeTrue();
            _fileSystem.Directory.Exists(oldPath).Should().BeFalse();
            _fileSystem.Directory.Exists(_fileSystem.Path.Combine(TargetRoot, @"Scenery\Europe\Switzerland\Zurich")).Should().BeFalse("empty old region folder should be cleaned up");
            org.Linker.TryGetLinkTarget(_fileSystem.Path.Combine(communityDir, "hasenstrick")).Should().Be(expectedNewPath, "Community junction should now point to the new relocated path");
        }
    }
}
