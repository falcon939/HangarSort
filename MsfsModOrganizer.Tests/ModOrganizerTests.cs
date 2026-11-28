using Xunit;
using Moq;
using FluentAssertions;
using MsfsModOrganizer.Services;
using MsfsModOrganizer.Models;
using MsfsModOrganizer.Tests.Mocks;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;

namespace MsfsModOrganizer.Tests
{
    public class ModOrganizerTests
    {
        private readonly MockFileSystem _fileSystem;
        private readonly Mock<IModDatabase> _dbMock;
        private readonly ModOrganizer _sut;
        private const string SourceRoot = @"C:\msfs_source";
        private const string TargetRoot = @"C:\msfs_organized";

        public ModOrganizerTests()
        {
            _fileSystem = new MockFileSystem();
            _fileSystem.Directory.CreateDirectory(SourceRoot);
            _fileSystem.Directory.CreateDirectory(TargetRoot);

            _dbMock = new MockDatabaseBuilder().SetupDefaults().Mock;
            _sut = new ModOrganizer(_dbMock.Object, _fileSystem);
        }

        [Fact]
        public void ScanAndAnalyze_CoordinatedWorkflow_ReturnsCategorizedMod()
        {
            // Arrange
            var modPath = _fileSystem.Path.Combine(SourceRoot, "KJFK-Kennedy-Scene");
            _fileSystem.Directory.CreateDirectory(modPath);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(modPath, "manifest.json"), 
                "{\"content_type\": \"SCENERY\", \"title\": \"Kennedy Airport\"}");

            // Act
            var mods = _sut.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false);

            // Assert
            mods.Should().HaveCount(1);
            var mod = mods[0];
            mod.Name.Should().Be("KJFK-Kennedy-Scene");
            mod.Category.Should().Be("scenery");
            mod.AirportCodes.Should().Contain("KJFK");
        }

        [Fact]
        public void ScanAndAnalyze_DetectsConflictsInternally()
        {
            // Arrange
            var mod1 = _fileSystem.Path.Combine(SourceRoot, "KJFK-Mod1");
            _fileSystem.Directory.CreateDirectory(mod1);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(mod1, "manifest.json"), "{}");

            var mod2 = _fileSystem.Path.Combine(SourceRoot, "KJFK-Mod2");
            _fileSystem.Directory.CreateDirectory(mod2);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(mod2, "manifest.json"), "{}");

            // Act
            var mods = _sut.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false);

            // Assert
            mods.Should().HaveCount(2);
            mods.Should().AllSatisfy(m => m.IsConflict.Should().BeTrue());
        }

        [Fact]
        public void ExecuteMove_MovesFoldersOnMockDisk()
        {
            // Arrange
            var modPath = _fileSystem.Path.Combine(SourceRoot, "MoveMe");
            _fileSystem.Directory.CreateDirectory(modPath);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(modPath, "manifest.json"), "{}");

            var mods = _sut.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false);
            
            int moved = _sut.ExecuteMove(mods, SourceRoot);

            // Assert
            moved.Should().Be(1);
            _fileSystem.Directory.Exists(modPath).Should().BeFalse();
            _fileSystem.Directory.Exists(mods[0].TargetPath).Should().BeTrue();
        }

        [Fact]
        public void ScanAndAnalyze_TargetHasOlderVersion_DetectsUpdate()
        {
            // Arrange Target (installed)
            var targetPath = _fileSystem.Path.Combine(TargetRoot, "Scenery", "Other", "test-mod");
            _fileSystem.Directory.CreateDirectory(targetPath);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(targetPath, "manifest.json"), 
                "{\"package_version\": \"1.0.0\"}");

            // Arrange Source (incoming)
            var sourcePath = _fileSystem.Path.Combine(SourceRoot, "test-mod");
            _fileSystem.Directory.CreateDirectory(sourcePath);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(sourcePath, "manifest.json"), 
                "{\"package_version\": \"2.0.0\"}");

            // Act
            var mods = _sut.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false);

            // Assert
            mods.Should().HaveCount(1);
            mods[0].IsUpdate.Should().BeTrue();
            mods[0].HasSameVersion.Should().BeFalse();
            mods[0].ConflictReason.Should().Contain("Update");
        }

        [Fact]
        public void ScanAndAnalyze_TargetHasSameVersion_DetectsSameVersion()
        {
            var targetPath = _fileSystem.Path.Combine(TargetRoot, "Scenery", "Other", "test-mod");
            _fileSystem.Directory.CreateDirectory(targetPath);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(targetPath, "manifest.json"), 
                "{\"package_version\": \"1.0.0\"}");

            var sourcePath = _fileSystem.Path.Combine(SourceRoot, "test-mod");
            _fileSystem.Directory.CreateDirectory(sourcePath);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(sourcePath, "manifest.json"), 
                "{\"package_version\": \"1.0.0\"}");

            var mods = _sut.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false);

            mods.Should().HaveCount(1);
            mods[0].HasSameVersion.Should().BeTrue();
            mods[0].IsUpdate.Should().BeFalse();
            mods[0].Warnings.Should().NotBeEmpty();
        }

        [Fact]
        public void ScanAndAnalyze_TargetHasNewerVersion_DetectsConflict()
        {
            var targetPath = _fileSystem.Path.Combine(TargetRoot, "Scenery", "Other", "test-mod");
            _fileSystem.Directory.CreateDirectory(targetPath);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(targetPath, "manifest.json"), 
                "{\"package_version\": \"3.0.0\"}");

            var sourcePath = _fileSystem.Path.Combine(SourceRoot, "test-mod");
            _fileSystem.Directory.CreateDirectory(sourcePath);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(sourcePath, "manifest.json"), 
                "{\"package_version\": \"1.0.0\"}");

            var mods = _sut.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false);

            mods.Should().HaveCount(1);
            mods[0].IsConflict.Should().BeTrue();
            mods[0].ConflictReason.Should().Contain("Downgrade collision");
        }

        [Fact]
        public void ScanAndAnalyze_Update_SetsExistingInstalledPath()
        {
            // Arrange: old version installed deep in the target tree
            var oldInstalledPath = _fileSystem.Path.Combine(TargetRoot, "Scenery", "Europe", "Germany", "test-mod");
            _fileSystem.Directory.CreateDirectory(oldInstalledPath);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(oldInstalledPath, "manifest.json"), 
                "{\"package_version\": \"1.0.0\"}");

            // Arrange: new version in source
            var sourcePath = _fileSystem.Path.Combine(SourceRoot, "test-mod");
            _fileSystem.Directory.CreateDirectory(sourcePath);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(sourcePath, "manifest.json"), 
                "{\"package_version\": \"2.0.0\"}");

            // Act
            var mods = _sut.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false);

            // Assert
            mods.Should().HaveCount(1);
            mods[0].IsUpdate.Should().BeTrue();
            mods[0].ExistingInstalledPath.Should().Be(oldInstalledPath);
        }

        [Fact]
        public void ScanAndAnalyze_SameVersion_SetsExistingInstalledPath()
        {
            // Arrange: same version installed in target
            var installedPath = _fileSystem.Path.Combine(TargetRoot, "Other", "test-mod");
            _fileSystem.Directory.CreateDirectory(installedPath);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(installedPath, "manifest.json"), 
                "{\"package_version\": \"1.0.0\"}");

            // Arrange: same version in source
            var sourcePath = _fileSystem.Path.Combine(SourceRoot, "test-mod");
            _fileSystem.Directory.CreateDirectory(sourcePath);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(sourcePath, "manifest.json"), 
                "{\"package_version\": \"1.0.0\"}");

            // Act
            var mods = _sut.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false);

            // Assert
            mods.Should().HaveCount(1);
            mods[0].HasSameVersion.Should().BeTrue();
            mods[0].ExistingInstalledPath.Should().Be(installedPath);
        }

        [Fact]
        public void ExecuteMove_Update_RemovesOldInstalledPathWhenDifferentFromTarget()
        {
            // Arrange: old mod installed at a different location than the new target
            var oldInstalledPath = _fileSystem.Path.Combine(TargetRoot, "Scenery", "Europe", "Germany", "test-mod");
            _fileSystem.Directory.CreateDirectory(oldInstalledPath);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(oldInstalledPath, "manifest.json"), 
                "{\"package_version\": \"1.0.0\"}");

            // Arrange: source mod
            var sourcePath = _fileSystem.Path.Combine(SourceRoot, "test-mod");
            _fileSystem.Directory.CreateDirectory(sourcePath);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(sourcePath, "manifest.json"), 
                "{\"package_version\": \"2.0.0\"}");

            // New target path differs from old installed path
            var newTargetPath = _fileSystem.Path.Combine(TargetRoot, "Other", "test-mod");

            var mod = new Mod(sourcePath, "test-mod")
            {
                IsUpdate = true,
                TargetPath = newTargetPath,
                ExistingInstalledPath = oldInstalledPath,
                PackageVersion = "2.0.0"
            };

            var moved = _sut.ExecuteMove(new List<Mod> { mod }, SourceRoot);

            // Assert
            moved.Should().Be(1);
            _fileSystem.Directory.Exists(oldInstalledPath).Should().BeFalse("old installed path should be removed");
            _fileSystem.Directory.Exists(newTargetPath).Should().BeTrue("mod should be moved to new target");
            _fileSystem.Directory.Exists(sourcePath).Should().BeFalse("source should no longer exist after move");
        }

        [Fact]
        public void ExecuteMove_Update_RemovesOldModAtSamePath()
        {
            // Arrange: old mod installed at the same location as the new target
            var targetPath = _fileSystem.Path.Combine(TargetRoot, "Other", "test-mod");
            _fileSystem.Directory.CreateDirectory(targetPath);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(targetPath, "old-file.txt"), "old content");

            // Arrange: source mod
            var sourcePath = _fileSystem.Path.Combine(SourceRoot, "test-mod");
            _fileSystem.Directory.CreateDirectory(sourcePath);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(sourcePath, "manifest.json"), 
                "{\"package_version\": \"2.0.0\"}");

            var mod = new Mod(sourcePath, "test-mod")
            {
                IsUpdate = true,
                TargetPath = targetPath,
                ExistingInstalledPath = targetPath, // same path
                PackageVersion = "2.0.0"
            };

            var moved = _sut.ExecuteMove(new List<Mod> { mod }, SourceRoot);

            // Assert
            moved.Should().Be(1);
            _fileSystem.Directory.Exists(targetPath).Should().BeTrue("mod should be at target path");
            _fileSystem.File.Exists(_fileSystem.Path.Combine(targetPath, "manifest.json")).Should().BeTrue("new mod files should exist");
        }

        [Fact]
        public void ExecuteMove_RemovesEmptyParentDirectory_WhenInsideSourcePath()
        {
            // Arrange: create a parent directory inside source root
            var parentDir = _fileSystem.Path.Combine(SourceRoot, "ExtractedArchive");
            _fileSystem.Directory.CreateDirectory(parentDir);

            // Mod inside the parent directory
            var modPath = _fileSystem.Path.Combine(parentDir, "MyMod");
            _fileSystem.Directory.CreateDirectory(modPath);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(modPath, "manifest.json"), "{}");

            var targetPath = _fileSystem.Path.Combine(TargetRoot, "Other", "MyMod");

            var mod = new Mod(modPath, "MyMod")
            {
                TargetPath = targetPath
            };

            // Act
            int moved = _sut.ExecuteMove(new List<Mod> { mod }, SourceRoot);

            // Assert
            moved.Should().Be(1);
            _fileSystem.Directory.Exists(targetPath).Should().BeTrue("mod should be moved to target");
            _fileSystem.Directory.Exists(modPath).Should().BeFalse("source mod folder should be gone");
            _fileSystem.Directory.Exists(parentDir).Should().BeFalse("empty parent folder should be removed");
            _fileSystem.Directory.Exists(SourceRoot).Should().BeTrue("source root should NEVER be deleted");
        }

        [Fact]
        public void ExecuteMove_DoesNotRemoveParentDirectory_IfNotEmpty()
        {
            // Arrange: when IncludeCompanionFiles is disabled, extra files stay in parentDir and parentDir is preserved
            var organizerKeepExtrasInSource = new ModOrganizer(_dbMock.Object, _fileSystem, new AppSettings { IncludeCompanionFiles = false });
            var parentDir = _fileSystem.Path.Combine(SourceRoot, "ExtractedArchiveWithReadme");
            _fileSystem.Directory.CreateDirectory(parentDir);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(parentDir, "readme.txt"), "important info");

            // Mod inside the parent directory
            var modPath = _fileSystem.Path.Combine(parentDir, "MyMod");
            _fileSystem.Directory.CreateDirectory(modPath);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(modPath, "manifest.json"), "{}");

            var targetPath = _fileSystem.Path.Combine(TargetRoot, "Other", "MyMod");

            var mod = new Mod(modPath, "MyMod")
            {
                TargetPath = targetPath
            };

            // Act
            int moved = organizerKeepExtrasInSource.ExecuteMove(new List<Mod> { mod }, SourceRoot);

            // Assert
            moved.Should().Be(1);
            _fileSystem.Directory.Exists(targetPath).Should().BeTrue("mod should be moved to target");
            _fileSystem.Directory.Exists(parentDir).Should().BeTrue("parent folder should NOT be removed because readme.txt remains");
            _fileSystem.File.Exists(_fileSystem.Path.Combine(parentDir, "readme.txt")).Should().BeTrue("extra files should remain intact when companion bundling is disabled");
        }

        [Fact]
        public void ExecuteMove_DoesNotRemoveSourceRoot()
        {
            // Arrange: Mod is directly inside SourceRoot
            var modPath = _fileSystem.Path.Combine(SourceRoot, "MyMod");
            _fileSystem.Directory.CreateDirectory(modPath);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(modPath, "manifest.json"), "{}");

            var targetPath = _fileSystem.Path.Combine(TargetRoot, "Other", "MyMod");

            var mod = new Mod(modPath, "MyMod")
            {
                TargetPath = targetPath
            };

            // Act
            int moved = _sut.ExecuteMove(new List<Mod> { mod }, SourceRoot);

            // Assert
            moved.Should().Be(1);
            _fileSystem.Directory.Exists(targetPath).Should().BeTrue();
            _fileSystem.Directory.Exists(SourceRoot).Should().BeTrue("source root must never be removed even if empty");
        }

        [Fact]
        public void ScanAndAnalyze_WithPreScannedResult_UsesProvidedModsDirectly()
        {
            var modPath = _fileSystem.Path.Combine(SourceRoot, "KJFK-PreScanned");
            _fileSystem.Directory.CreateDirectory(modPath);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(modPath, "manifest.json"), "{\"content_type\": \"SCENERY\", \"title\": \"KJFK\"}");

            var preScanned = _sut.PreScanSource(SourceRoot);
            var mods = _sut.ScanAndAnalyze(SourceRoot, TargetRoot, extractArchives: false, preScanned: preScanned);

            mods.Should().ContainSingle(m => m.Name == "KJFK-PreScanned" && m.Category == "scenery");
        }
    }
}
