using Xunit;
using FluentAssertions;
using MsfsModOrganizer.Models;
using MsfsModOrganizer.Services;
using MsfsModOrganizer.Tests.Mocks;
using System.Collections.Generic;

namespace MsfsModOrganizer.Tests
{
    public class ConflictDetectorTests
    {
        private readonly IModDatabase _db;
        private readonly ConflictDetector _sut;

        public ConflictDetectorTests()
        {
            _db = new MockDatabaseBuilder().SetupDefaults().Object;
            _sut = new ConflictDetector(_db);
        }

        [Fact]
        public void DetectConflicts_SameIdenticalCode_IdentifiesConflict()
        {
            // Arrange
            var mod1 = new Mod("mod1", "mod1") { AirportCodes = new List<string> { "KJFK" } };
            var mod2 = new Mod("mod2", "mod2") { AirportCodes = new List<string> { "KJFK" } };
            var mod3 = new Mod("mod3", "mod3") { AirportCodes = new List<string> { "LSPK" } };

            // Act
            var (mods, count) = _sut.DetectConflicts(new List<Mod> { mod1, mod2, mod3 });

            // Assert
            count.Should().Be(2);
            mod1.IsConflict.Should().BeTrue();
            mod2.IsConflict.Should().BeTrue();
            mod3.IsConflict.Should().BeFalse();
        }

        [Fact]
        public void DetectConflicts_AliasCodes_IdentifiesConflict()
        {
            // Arrange
            // EDSV and DE-0047 resolve to the same internal Ident in MockDatabase
            var mod1 = new Mod("mod-edsv", "mod-edsv") { AirportCodes = new List<string> { "EDSV" } };
            var mod2 = new Mod("mod-de0047", "mod-de0047") { AirportCodes = new List<string> { "DE-0047" } };

            // Act
            var (mods, count) = _sut.DetectConflicts(new List<Mod> { mod1, mod2 });

            // Assert
            count.Should().Be(2);
            mod1.IsConflict.Should().BeTrue();
            mod2.IsConflict.Should().BeTrue();
        }

        [Fact]
        public void DetectConflicts_MultipleCodesPerMod_CrossConflict()
        {
            // Arrange
            var mod1 = new Mod("mod1", "mod1") { AirportCodes = new List<string> { "KJFK", "LSPK" } };
            var mod2 = new Mod("mod2", "mod2") { AirportCodes = new List<string> { "KJFK" } };

            // Act
            var (_, count) = _sut.DetectConflicts(new List<Mod> { mod1, mod2 });

            // Assert
            count.Should().Be(2);
            mod1.IsConflict.Should().BeTrue();
            mod2.IsConflict.Should().BeTrue();
        }

        [Fact]
        public void DetectConflicts_MultipleVersionsInSource_OverridesOlder()
        {
            // Arrange
            var modOld = new Mod("path1", "a32nx") { PackageVersion = "0.1.0" };
            var modNew = new Mod("path2", "a32nx") { PackageVersion = "0.2.0" };
            var modDuplicate = new Mod("path3", "a32nx") { PackageVersion = "0.2.0" };

            // Act
            var (_, count) = _sut.DetectConflicts(new List<Mod> { modOld, modNew, modDuplicate });

            // Assert
            count.Should().Be(2);
            modNew.IsConflict.Should().BeFalse(); // one of the 0.2.0 versions survives
            modOld.IsConflict.Should().BeTrue();
            modOld.ConflictReason.Should().Contain("v0.2.0");
            modDuplicate.IsConflict.Should().BeTrue(); // The duplicate gets overridden
        }

        [Fact]
        public void DetectConflicts_ManualSelectionOverridesVersion_OverridesOlder()
        {
            // Arrange
            var modUnselected = new Mod("path1", "a32nx") { PackageVersion = "0.0.0" };
            var modSelected = new Mod("path2", "a32nx") { PackageVersion = "0.0.0", IsManuallySelectedVersion = true };

            // Act
            var (_, count) = _sut.DetectConflicts(new List<Mod> { modUnselected, modSelected });

            // Assert
            count.Should().Be(1);
            modSelected.IsConflict.Should().BeFalse();
            modUnselected.IsConflict.Should().BeTrue();
        }

        [Fact]
        public void DetectConflicts_ManualSelectionOverridesHigherVersion()
        {
            // Arrange
            var modHigher = new Mod("path1", "a32nx") { PackageVersion = "0.2.0" };
            var modSelectedLower = new Mod("path2", "a32nx") { PackageVersion = "0.1.0", IsManuallySelectedVersion = true };

            // Act
            var (_, count) = _sut.DetectConflicts(new List<Mod> { modHigher, modSelectedLower });

            // Assert
            count.Should().Be(1);
            modSelectedLower.IsConflict.Should().BeFalse();
            modHigher.IsConflict.Should().BeTrue();
        }
    }
}
