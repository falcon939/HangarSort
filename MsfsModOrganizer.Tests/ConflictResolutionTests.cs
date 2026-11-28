using System.Collections.Generic;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using FluentAssertions;
using Moq;
using MsfsModOrganizer.Models;
using MsfsModOrganizer.Services;
using MsfsModOrganizer.Tests.Mocks;
using MsfsModOrganizer.ViewModels;
using Xunit;

namespace MsfsModOrganizer.Tests
{
    public class ConflictResolutionTests
    {
        private readonly MockFileSystem _fileSystem;
        private readonly Mock<IModDatabase> _dbMock;
        private readonly ModOrganizer _organizer;
        private const string SourceRoot = @"C:\msfs_source";
        private const string TargetRoot = @"C:\msfs_organized";

        public ConflictResolutionTests()
        {
            _fileSystem = new MockFileSystem();
            _fileSystem.Directory.CreateDirectory(SourceRoot);
            _fileSystem.Directory.CreateDirectory(TargetRoot);

            _dbMock = new MockDatabaseBuilder().SetupDefaults().Mock;
            _organizer = new ModOrganizer(_dbMock.Object, _fileSystem);
        }

        private string CreateModFolder(string root, string relativeFolder, string jsonManifest)
        {
            var modPath = _fileSystem.Path.Combine(root, relativeFolder);
            _fileSystem.Directory.CreateDirectory(modPath);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(modPath, "manifest.json"), jsonManifest);
            return modPath;
        }

        [Fact]
        public void ExecuteMove_SkipsUnresolvedConflictsByDefault()
        {
            var mod1Path = CreateModFolder(SourceRoot, "KJFK-Payware", "{\"content_type\": \"SCENERY\", \"title\": \"KJFK Airport\"}");
            var mod2Path = CreateModFolder(SourceRoot, "KJFK-Freeware", "{\"content_type\": \"SCENERY\", \"title\": \"KJFK Freeware\"}");
            var readyPath = CreateModFolder(SourceRoot, "LSPK-Scene", "{\"content_type\": \"SCENERY\", \"title\": \"LSPK Hasenstrick\"}");

            var mods = _organizer.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false);
            mods.Count(m => m.IsUnresolvedConflict).Should().Be(2);
            mods.Count(m => m.CanMove).Should().Be(1);

            int moved = _organizer.ExecuteMove(mods, SourceRoot);

            moved.Should().Be(1);
            _fileSystem.Directory.Exists(mod1Path).Should().BeTrue("unresolved conflict must remain in source");
            _fileSystem.Directory.Exists(mod2Path).Should().BeTrue("unresolved conflict must remain in source");
            _fileSystem.Directory.Exists(readyPath).Should().BeFalse("non-conflicted mod should be moved");
        }

        [Fact]
        public void ResolveConflict_KeepThisSkipOthers_MovesChosenModAndSkipsSibling()
        {
            var paywarePath = CreateModFolder(SourceRoot, "KJFK-Payware", "{\"content_type\": \"SCENERY\", \"title\": \"KJFK Airport\", \"package_version\": \"2.0.0\"}");
            var freewarePath = CreateModFolder(SourceRoot, "KJFK-Freeware", "{\"content_type\": \"SCENERY\", \"title\": \"KJFK Freeware\", \"package_version\": \"1.0.0\"}");

            var mods = _organizer.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false);
            var payware = mods.Single(m => m.Name == "KJFK-Payware");
            var freeware = mods.Single(m => m.Name == "KJFK-Freeware");

            var vm = new ConflictResolutionViewModel(
                payware,
                mods,
                recheckConflicts: () => _organizer.ReCheckConflicts(mods, TargetRoot));

            vm.CanKeepThisSkipOthers.Should().BeTrue();
            vm.SelectedResolution = ConflictResolution.KeepThisSkipOthers;
            vm.ApplyResolution();

            payware.CanMove.Should().BeTrue();
            payware.IsConflictResolved.Should().BeTrue();
            freeware.IsSkipped.Should().BeTrue();
            freeware.CanMove.Should().BeFalse();

            int moved = _organizer.ExecuteMove(mods, SourceRoot);

            moved.Should().Be(1);
            _fileSystem.Directory.Exists(payware.TargetPath).Should().BeTrue();
            _fileSystem.Directory.Exists(paywarePath).Should().BeFalse();
            _fileSystem.Directory.Exists(freewarePath).Should().BeTrue("skipped mod stays in source");
        }

        [Fact]
        public void ResolveConflict_ReplaceTarget_DeletesInstalledConflictingModAndInstallsIncoming()
        {
            var oldInstalledPath = CreateModFolder(TargetRoot, @"Scenery\North America\United States\New York\freeware-kjfk",
                "{\"content_type\": \"SCENERY\", \"title\": \"KJFK Old\", \"package_version\": \"1.0.0\"}");
            // Ensure AirportCodes populated on target scan via ContentHistory or title? ModScanner loads manifest; add ContentHistory so FindMods detects KJFK
            var historyDir = _fileSystem.Path.Combine(oldInstalledPath, "ContentInfo", "freeware-kjfk");
            _fileSystem.Directory.CreateDirectory(historyDir);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(historyDir, "ContentHistory.json"),
                "{\"items\": [{\"type\": \"Airport\", \"content\": \"KJFK\"}]}");

            var incomingPath = CreateModFolder(SourceRoot, "inibuilds-kjfk",
                "{\"content_type\": \"SCENERY\", \"title\": \"KJFK Airport\", \"package_version\": \"2.1.0\"}");

            var mods = _organizer.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false);
            var incoming = mods.Single();

            incoming.IsConflict.Should().BeTrue();
            incoming.ConflictingTargetMods.Should().ContainSingle(m => m.Name == "freeware-kjfk");

            var vm = new ConflictResolutionViewModel(
                incoming,
                mods,
                recheckConflicts: () => _organizer.ReCheckConflicts(mods, TargetRoot));

            vm.CanReplaceTarget.Should().BeTrue();
            vm.CanInstallAnyway.Should().BeTrue();
            vm.SelectedResolution = ConflictResolution.ReplaceTarget;
            vm.ApplyResolution();

            int moved = _organizer.ExecuteMove(mods, SourceRoot);

            moved.Should().Be(1);
            _fileSystem.Directory.Exists(oldInstalledPath).Should().BeFalse("conflicting target mod should be removed");
            _fileSystem.Directory.Exists(incoming.TargetPath).Should().BeTrue("incoming mod should be installed");
            _fileSystem.Directory.Exists(incomingPath).Should().BeFalse();
        }

        [Fact]
        public void ResolveConflict_InstallAnyway_KeepsExistingTargetModAndInstallsIncoming()
        {
            var existingInstalledPath = CreateModFolder(TargetRoot, @"Scenery\North America\United States\New York\gsx-kjfk",
                "{\"content_type\": \"SCENERY\", \"package_version\": \"1.0.0\"}");
            var historyDir = _fileSystem.Path.Combine(existingInstalledPath, "ContentInfo", "gsx-kjfk");
            _fileSystem.Directory.CreateDirectory(historyDir);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(historyDir, "ContentHistory.json"),
                "{\"items\": [{\"type\": \"Airport\", \"content\": \"KJFK\"}]}");

            var incomingPath = CreateModFolder(SourceRoot, "inibuilds-kjfk",
                "{\"content_type\": \"SCENERY\", \"title\": \"KJFK Airport\", \"package_version\": \"2.0.0\"}");

            var mods = _organizer.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false);
            var incoming = mods.Single();

            var vm = new ConflictResolutionViewModel(incoming, mods);
            vm.CanInstallAnyway.Should().BeTrue();
            vm.SelectedResolution = ConflictResolution.InstallAnyway;
            vm.ApplyResolution();

            int moved = _organizer.ExecuteMove(mods, SourceRoot);

            moved.Should().Be(1);
            _fileSystem.Directory.Exists(existingInstalledPath).Should().BeTrue("existing mod must be kept when InstallAnyway is selected");
            _fileSystem.Directory.Exists(incoming.TargetPath).Should().BeTrue("incoming mod must also be installed");
        }

        [Fact]
        public void ResolveConflict_DowngradeCollision_DisablesInstallAnywayAndAllowsReplaceTarget()
        {
            var installedPath = CreateModFolder(TargetRoot, @"Other\my-addon", "{\"package_version\": \"3.0.0\"}");
            var sourcePath = CreateModFolder(SourceRoot, "my-addon", "{\"package_version\": \"1.5.0\"}");

            var mods = _organizer.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false);
            var incoming = mods.Single();

            incoming.IsConflict.Should().BeTrue();
            incoming.ConflictTypes.Should().Contain(ConflictType.TargetDowngrade);

            var vm = new ConflictResolutionViewModel(incoming, mods);
            vm.CanInstallAnyway.Should().BeFalse("exact same folder name cannot coexist without replacing");
            vm.CanReplaceTarget.Should().BeTrue();

            vm.SelectedResolution = ConflictResolution.ReplaceTarget;
            vm.ApplyResolution();

            int moved = _organizer.ExecuteMove(mods, SourceRoot);
            moved.Should().Be(1);
            _fileSystem.Directory.Exists(installedPath).Should().BeTrue();
            _fileSystem.File.ReadAllText(_fileSystem.Path.Combine(installedPath, "manifest.json")).Should().Contain("1.5.0");
            _fileSystem.Directory.Exists(sourcePath).Should().BeFalse();
        }

        [Fact]
        public void ResolveConflict_DeleteOtherSourceMod_RemovesModFromDiskAndClearsConflict()
        {
            var mod1Path = CreateModFolder(SourceRoot, @"Wrapper\KJFK-Keep", "{\"content_type\": \"SCENERY\", \"title\": \"KJFK Keep\"}");
            var mod2Path = CreateModFolder(SourceRoot, @"Wrapper2\KJFK-DeleteMe", "{\"content_type\": \"SCENERY\", \"title\": \"KJFK Delete\"}");

            var mods = _organizer.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false);
            var keepMod = mods.Single(m => m.Name == "KJFK-Keep");
            var deleteMod = mods.Single(m => m.Name == "KJFK-DeleteMe");

            var vm = new ConflictResolutionViewModel(
                keepMod,
                mods,
                recheckConflicts: () => _organizer.ReCheckConflicts(mods, TargetRoot),
                deleteSourceModFunc: m =>
                {
                    if (_organizer.DeleteSourceMod(m, SourceRoot))
                    {
                        mods.Remove(m);
                        _organizer.ReCheckConflicts(mods, TargetRoot);
                        return true;
                    }
                    return false;
                });

            bool deleted = vm.DeleteOtherSourceMod(deleteMod);

            deleted.Should().BeTrue();
            _fileSystem.Directory.Exists(mod2Path).Should().BeFalse("deleted source mod folder should be gone");
            _fileSystem.Directory.Exists(_fileSystem.Path.Combine(SourceRoot, "Wrapper2")).Should().BeFalse("empty wrapper folder should be cleaned up");
            keepMod.IsConflict.Should().BeFalse("remaining mod should no longer be conflicted");
            keepMod.IsReady.Should().BeTrue();
        }

        [Fact]
        public void ExecuteMove_CrossVolume_CopiesAndDeletesSource()
        {
            const string DifferentDriveTarget = @"D:\MSFS\Community";
            _fileSystem.Directory.CreateDirectory(DifferentDriveTarget);

            var modPath = CreateModFolder(SourceRoot, "CrossDriveMod", "{\"package_version\": \"1.2.0\"}");
            var mods = _organizer.ScanAndAnalyze(SourceRoot, DifferentDriveTarget, extractArchives: false);

            int moved = _organizer.ExecuteMove(mods, SourceRoot);

            moved.Should().Be(1);
            _fileSystem.Directory.Exists(modPath).Should().BeFalse();
            _fileSystem.Directory.Exists(mods[0].TargetPath).Should().BeTrue();
            _fileSystem.File.Exists(_fileSystem.Path.Combine(mods[0].TargetPath, "manifest.json")).Should().BeTrue();
        }

        [Fact]
        public void ExecuteMove_MultiSelectSubsetUpdates_UpdatesAllSelectedModsAndRemovesOldFilesFirst()
        {
            // Arrange: 3 installed mods in Target (each containing a stale legacy file that does NOT exist in v2.0.0)
            var oldMod1 = CreateModFolder(TargetRoot, @"Aircraft\Boeing\mod-alpha", "{\"content_type\": \"AIRCRAFT\", \"manufacturer\": \"Boeing\", \"package_version\": \"1.0.0\"}");
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(oldMod1, "stale_v1_file.txt"), "must be deleted");

            var oldMod2 = CreateModFolder(TargetRoot, @"Other\mod-beta", "{\"package_version\": \"1.0.0\"}");
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(oldMod2, "stale_v1_file.txt"), "must be deleted");

            var oldMod3 = CreateModFolder(TargetRoot, @"Other\mod-gamma", "{\"package_version\": \"1.0.0\"}");

            // Arrange: 3 updates in Source
            CreateModFolder(SourceRoot, "mod-alpha", "{\"content_type\": \"AIRCRAFT\", \"manufacturer\": \"Boeing\", \"package_version\": \"2.0.0\"}");
            CreateModFolder(SourceRoot, "mod-beta", "{\"package_version\": \"2.0.0\"}");
            var gammaSource = CreateModFolder(SourceRoot, "mod-gamma", "{\"package_version\": \"2.0.0\"}");

            var allMods = _organizer.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false);
            allMods.Should().HaveCount(3);
            allMods.Should().AllSatisfy(m => m.IsUpdate.Should().BeTrue());

            // Select 2 of the 3 updates (mod-alpha and mod-beta)
            var selectedUpdates = allMods.Where(m => m.Name == "mod-alpha" || m.Name == "mod-beta").ToList();

            // Act
            int moved = _organizer.ExecuteMove(selectedUpdates, SourceRoot, targetBasePath: TargetRoot);

            // Assert: BOTH selected mods are updated, old stale files are completely gone, and unselected mod-gamma stays in Source
            moved.Should().Be(2);
            _fileSystem.File.Exists(_fileSystem.Path.Combine(oldMod1, "stale_v1_file.txt")).Should().BeFalse("old mod directory must be removed before installing new mod");
            _fileSystem.File.ReadAllText(_fileSystem.Path.Combine(oldMod1, "manifest.json")).Should().Contain("2.0.0");

            _fileSystem.File.Exists(_fileSystem.Path.Combine(oldMod2, "stale_v1_file.txt")).Should().BeFalse("old mod directory must be removed before installing new mod");
            _fileSystem.File.ReadAllText(_fileSystem.Path.Combine(oldMod2, "manifest.json")).Should().Contain("2.0.0");

            _fileSystem.Directory.Exists(gammaSource).Should().BeTrue("unselected mod should remain in source");
            _fileSystem.File.ReadAllText(_fileSystem.Path.Combine(oldMod3, "manifest.json")).Should().Contain("1.0.0");
        }

        [Fact]
        public void BatchResolveConflict_MultipleDowngrades_ReplacesAllSelectedTargets()
        {
            var target1 = CreateModFolder(TargetRoot, @"Other\addon-one", "{\"package_version\": \"3.0.0\"}");
            var target2 = CreateModFolder(TargetRoot, @"Other\addon-two", "{\"package_version\": \"3.0.0\"}");

            CreateModFolder(SourceRoot, "addon-one", "{\"package_version\": \"2.0.0\"}");
            CreateModFolder(SourceRoot, "addon-two", "{\"package_version\": \"2.0.0\"}");

            var allMods = _organizer.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false);
            allMods.Should().HaveCount(2);
            allMods.Should().AllSatisfy(m => m.IsUnresolvedConflict.Should().BeTrue());

            var vm = new ConflictResolutionViewModel(
                allMods,
                allMods,
                recheckConflicts: () => _organizer.ReCheckConflicts(allMods, TargetRoot));

            vm.IsBatchMode.Should().BeTrue();
            vm.CanReplaceTarget.Should().BeTrue();
            vm.SelectedResolution = ConflictResolution.ReplaceTarget;
            vm.ApplyResolution();

            allMods.Should().AllSatisfy(m => m.CanMove.Should().BeTrue());

            int moved = _organizer.ExecuteMove(allMods, SourceRoot, targetBasePath: TargetRoot);
            moved.Should().Be(2);
            _fileSystem.File.ReadAllText(_fileSystem.Path.Combine(target1, "manifest.json")).Should().Contain("2.0.0");
            _fileSystem.File.ReadAllText(_fileSystem.Path.Combine(target2, "manifest.json")).Should().Contain("2.0.0");
        }

        [Fact]
        public void ReAnalyzeMods_BatchUpdatesMultipleModsInSinglePass()
        {
            CreateModFolder(SourceRoot, "mystery-mod-1", "{}");
            CreateModFolder(SourceRoot, "mystery-mod-2", "{}");

            var mods = _organizer.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false);
            mods.Should().AllSatisfy(m => m.Category.Should().Be("other"));

            _organizer.Overrides.SetOverride("mystery-mod-1", "category", "library", autoSave: false);
            _organizer.Overrides.SetOverride("mystery-mod-2", "category", "library", autoSave: false);

            _organizer.ReAnalyzeMods(mods, mods, TargetRoot);

            mods.Should().AllSatisfy(m =>
            {
                m.Category.Should().Be("library");
                m.TargetPath.Should().Contain(@"Scenery\Libraries");
            });
        }
    }
}
