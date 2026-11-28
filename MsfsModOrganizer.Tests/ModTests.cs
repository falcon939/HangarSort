using Xunit;
using FluentAssertions;
using MsfsModOrganizer.Models;
using System.ComponentModel;

namespace MsfsModOrganizer.Tests
{
    public class ModTests
    {
        [Fact]
        public void PropertyChanged_TriggeredOnNameChange()
        {
            // Arrange
            var mod = new Mod();
            string? changedProp = null;
            mod.PropertyChanged += (s, e) => changedProp = e.PropertyName;

            // Act
            mod.Name = "New Name";

            // Assert
            changedProp.Should().Be(nameof(Mod.Name));
            mod.Name.Should().Be("New Name");
        }

        [Fact]
        public void PropertyChanged_TriggeredOnCategoryChange()
        {
            // Arrange
            var mod = new Mod();
            var firedProps = new System.Collections.Generic.List<string>();
            mod.PropertyChanged += (s, e) => { if (e.PropertyName != null) firedProps.Add(e.PropertyName); };

            // Act
            mod.Category = "scenery";

            // Assert
            firedProps.Should().Contain(nameof(Mod.Category));
            mod.Category.Should().Be("scenery");
        }

        [Fact]
        public void IsReady_UpdatesWhenConflictChanges()
        {
            // Arrange
            var mod = new Mod { IsConflict = false, IsUpdate = false };
            mod.IsReady.Should().BeTrue();
            
            bool isReadyFired = false;
            mod.PropertyChanged += (s, e) => {
                if (e.PropertyName == nameof(Mod.IsReady)) isReadyFired = true;
            };

            // Act
            mod.IsConflict = true;

            // Assert
            mod.IsReady.Should().BeFalse();
            isReadyFired.Should().BeTrue();
        }

        [Fact]
        public void DisplayTooltip_UpdatesWhenConflictReasonChanges()
        {
            // Arrange
            var mod = new Mod { ConflictReason = "" };
            
            bool tooltipFired = false;
            mod.PropertyChanged += (s, e) => {
                if (e.PropertyName == nameof(Mod.DisplayTooltip)) tooltipFired = true;
            };

            // Act
            mod.ConflictReason = "Overlap with X";

            // Assert
            mod.DisplayTooltip.Should().Be("Overlap with X");
            tooltipFired.Should().BeTrue();
        }

        [Fact]
        public void VersionTuple_ParsesCorrectly()
        {
            // Arrange
            var mod = new Mod { PackageVersion = "1.2.3" };

            // Act
            var version = mod.VersionTuple;

            // Assert
            version.Major.Should().Be(1);
            version.Minor.Should().Be(2);
            version.Build.Should().Be(3);
        }

        [Fact]
        public void VersionTuple_InvalidVersion_ReturnsZero()
        {
            // Arrange
            var mod = new Mod { PackageVersion = "invalid" };

            // Act
            var version = mod.VersionTuple;

            // Assert
            version.Should().Be(new System.Version(0, 0, 0));
        }
    }
}
