using Xunit;
using FluentAssertions;
using MsfsModOrganizer.Services;
using System;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;

namespace MsfsModOrganizer.Tests
{
    public class SettingsManagerTests
    {
        private readonly MockFileSystem _fileSystem;
        private readonly string _testFile;
        private readonly SettingsManager _sut;

        public SettingsManagerTests()
        {
            _fileSystem = new MockFileSystem();
            _testFile = @"C:\settings\settings_test.json";
            _sut = new SettingsManager(_testFile, _fileSystem);
        }

        [Fact]
        public void Initialized_WithDefaultValues()
        {
            _sut.Current.Should().NotBeNull();
            _sut.Current.Theme.Should().Be("dark");
            _sut.Current.WindowGeometry.Should().Be("1200x800");
        }

        [Fact]
        public void SaveAndLoad_RoundTrip_MaintainsData()
        {
            // Arrange
            _sut.Current.SourcePath = @"C:\FS\Community";
            _sut.Current.TargetPath = @"C:\FS\Managed";
            _sut.Current.Theme = "light";

            // Act
            _sut.Save();
            var newManager = new SettingsManager(_testFile, _fileSystem);

            // Assert
            newManager.Current.SourcePath.Should().Be(@"C:\FS\Community");
            newManager.Current.TargetPath.Should().Be(@"C:\FS\Managed");
            newManager.Current.Theme.Should().Be("light");
        }

        [Fact]
        public void Load_NonExistentFile_DefaultsToNewSettings()
        {
            // Arrange
            var nonExistentFile = @"C:\missing\settings.json";

            // Act
            var manager = new SettingsManager(nonExistentFile, _fileSystem);

            // Assert
            manager.Current.Should().NotBeNull();
            manager.Current.SourcePath.Should().BeEmpty();
        }

        [Fact]
        public void DefaultConfigDir_UsesHangarSort_AndMigratesLegacyDirectoryOnce()
        {
            SettingsManager.DEFAULT_CONFIG_DIR.Should().EndWith(".hangarsort");

            var fs = new MockFileSystem();
            var legacyDir = @"C:\Users\Pilot\.msfs_mod_organizer";
            var newDir = @"C:\Users\Pilot\.hangarsort";
            fs.Directory.CreateDirectory(fs.Path.Combine(legacyDir, "data"));
            fs.File.WriteAllText(fs.Path.Combine(legacyDir, "settings_v3.json"), """{"SourcePath":"D:\\Downloads"}""");
            fs.File.WriteAllText(fs.Path.Combine(legacyDir, "linker_presets_v1.json"), "[]");
            fs.File.WriteAllText(fs.Path.Combine(legacyDir, "data", "airports.csv"), "id,ident");

            SettingsManager.MigrateLegacyDirectoryIfNeeded(legacyDir, newDir, fs).Should().BeTrue();
            fs.File.Exists(fs.Path.Combine(newDir, "settings_v3.json")).Should().BeTrue();
            fs.File.Exists(fs.Path.Combine(newDir, "linker_presets_v1.json")).Should().BeTrue();
            fs.File.Exists(fs.Path.Combine(newDir, "data", "airports.csv")).Should().BeTrue();

            // Second call is a no-op once settings_v3.json exists in .hangarsort
            SettingsManager.MigrateLegacyDirectoryIfNeeded(legacyDir, newDir, fs).Should().BeFalse();
        }
    }
}

