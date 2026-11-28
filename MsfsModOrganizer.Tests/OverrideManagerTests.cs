using Xunit;
using FluentAssertions;
using MsfsModOrganizer.Services;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System;

namespace MsfsModOrganizer.Tests
{
    public class OverrideManagerTests
    {
        private readonly MockFileSystem _fileSystem;
        private readonly string _testFile;
        private readonly OverrideManager _sut;

        public OverrideManagerTests()
        {
            _fileSystem = new MockFileSystem();
            _testFile = @"C:\settings\mod_overrides_test.json";
            _sut = new OverrideManager(_testFile, _fileSystem);
        }

        [Fact]
        public void Initialization_Empty_HasNoOverrides()
        {
            _sut.AllOverrides.Should().BeEmpty();
        }

        [Fact]
        public void SetOverride_ValidValue_SavesAndRetrieves()
        {
            // Act
            _sut.SetOverride("my-mod", "manufacturer", "Boeing");

            // Assert
            _sut.GetOverride("my-mod", "manufacturer").Should().Be("Boeing");
            _fileSystem.File.Exists(_testFile).Should().BeTrue();
        }

        [Fact]
        public void GetOverride_NonExistent_ReturnsNull()
        {
            _sut.GetOverride("unknown", "key").Should().BeNull();
        }

        [Fact]
        public void SetOverride_NullValue_RemovesOverride()
        {
            // Arrange
            _sut.SetOverride("mod1", "category", "aircraft");
            
            // Act
            _sut.SetOverride("mod1", "category", null); // Should remove

            // Assert
            _sut.GetOverride("mod1", "category").Should().BeNull();
            _sut.AllOverrides.Should().NotContainKey("mod1");
        }

        [Fact]
        public void SetOverride_EmptyValue_SavesEmptyString()
        {
            // Arrange
            _sut.SetOverride("mod1", "category", "aircraft");
            
            // Act
            _sut.SetOverride("mod1", "category", ""); // Should save empty string

            // Assert
            _sut.GetOverride("mod1", "category").Should().Be("");
            _sut.AllOverrides.Should().ContainKey("mod1");
        }

        [Fact]
        public void Persistence_SaveAndReload_MaintainsData()
        {
            // Arrange
            _sut.SetOverride("mod1", "category", "scenery");
            _sut.SetOverride("mod2", "icao", "KLAX");

            // Act
            var newManager = new OverrideManager(_testFile, _fileSystem);

            // Assert
            newManager.GetOverride("mod1", "category").Should().Be("scenery");
            newManager.GetOverride("mod2", "icao").Should().Be("KLAX");
        }

        [Fact]
        public void Load_CorruptedFile_HandlesGracefully()
        {
            // Arrange
            var dirName = _fileSystem.Path.GetDirectoryName(_testFile);
            if (dirName != null) _fileSystem.Directory.CreateDirectory(dirName);
            _fileSystem.File.WriteAllText(_testFile, "{ invalid json }");

            // Act
            var corruptedManager = new OverrideManager(_testFile, _fileSystem);

            // Assert
            corruptedManager.AllOverrides.Should().BeEmpty();
        }
    }
}

