using Xunit;
using FluentAssertions;
using MsfsModOrganizer.Services;
using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;

namespace MsfsModOrganizer.Tests
{
    public class ModScannerTests
    {
        private readonly MockFileSystem _fileSystem;
        private readonly ModScanner _sut;
        private const string TempRoot = @"C:\msfs_test";

        public ModScannerTests()
        {
            _fileSystem = new MockFileSystem();
            _fileSystem.Directory.CreateDirectory(TempRoot);
            _sut = new ModScanner(_fileSystem);
        }

        private void CreateFakeMod(string name, string relativePath)
        {
            var modPath = _fileSystem.Path.Combine(TempRoot, relativePath, name);
            _fileSystem.Directory.CreateDirectory(modPath);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(modPath, "manifest.json"), "{\"title\": \"Test Mod\"}");
        }

        private void CreateFakeArchive(string name)
        {
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(TempRoot, name), "dummy content");
        }

        [Fact]
        public void FindMods_FindsSingleModAtRoot()
        {
            // Arrange
            CreateFakeMod("test-mod", "");

            // Act
            var (mods, archives) = _sut.FindMods(TempRoot);

            // Assert
            mods.Should().HaveCount(1);
            mods[0].Name.Should().Be("test-mod");
            archives.Should().BeEmpty();
        }

        [Fact]
        public void FindMods_FindsNestedMod()
        {
            // Arrange
            CreateFakeMod("nested-mod", @"level1\level2");

            // Act
            var (mods, archives) = _sut.FindMods(TempRoot);

            // Assert
            mods.Should().HaveCount(1);
            mods[0].Name.Should().Be("nested-mod");
        }

        [Fact]
        public void FindMods_FindsArchives()
        {
            // Arrange
            CreateFakeArchive("scenery.zip");
            CreateFakeArchive("plane.7z");

            // Act
            var (mods, archives) = _sut.FindMods(TempRoot);

            // Assert
            archives.Should().HaveCount(2);
            archives.Should().Contain(s => s.EndsWith("scenery.zip"));
            archives.Should().Contain(s => s.EndsWith("plane.7z"));
        }

        [Fact]
        public void FindMods_RespectsMaxDepth()
        {
            // Arrange
            CreateFakeMod("deep-mod", @"d1\d2\d3\d4");

            // Act
            var (mods, _) = _sut.FindMods(TempRoot, maxDepth: 2);

            // Assert
            mods.Should().BeEmpty();
        }

        [Fact]
        public void FindMods_StopsRecursionAfterModFound()
        {
            // Arrange
            var modPath = _fileSystem.Path.Combine(TempRoot, "parent-mod");
            _fileSystem.Directory.CreateDirectory(modPath);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(modPath, "manifest.json"), "{}");
            
            var subPath = _fileSystem.Path.Combine(modPath, "sub-folder");
            _fileSystem.Directory.CreateDirectory(subPath);
            _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(subPath, "manifest.json"), "{}");

            // Act
            var (mods, _) = _sut.FindMods(TempRoot);

            // Assert
            mods.Should().HaveCount(1);
            mods[0].Name.Should().Be("parent-mod");
        }
    }
}

