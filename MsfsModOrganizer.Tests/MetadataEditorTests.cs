using Xunit;
using FluentAssertions;
using MsfsModOrganizer.Models;
using MsfsModOrganizer.Services;
using MsfsModOrganizer.ViewModels;
using MsfsModOrganizer.Tests.Mocks;
using System.Collections.Generic;
using System.IO.Abstractions.TestingHelpers;

namespace MsfsModOrganizer.Tests
{
    public class MetadataEditorTests
    {
        private readonly IModDatabase _db;
        private readonly OverrideManager _overrides;
        private readonly MockFileSystem _fs;

        public MetadataEditorTests()
        {
            _db = new MockDatabaseBuilder().SetupDefaults().Object;
            _fs = new MockFileSystem();
            _overrides = new OverrideManager("overrides.json", _fs);
        }

        [Fact]
        public void Autofill_UnknownIcao_GuessesLocation()
        {
            // Arrange
            var mods = new List<Mod> { new Mod("test", "test") };
            var vm = new MetadataEditorViewModel(_db, _overrides, mods);
            vm.Icao = "edaa"; // Lowercase

            // Act
            vm.AutoFillIcao();

            // Assert
            vm.Icao.Should().Be("EDAA"); // Normalized
            vm.Country.Should().Be("Germany");
            vm.Continent.Should().Be("Europe");
        }

        [Fact]
        public void Save_PersistsCategoryOverride()
        {
            // Arrange
            var mods = new List<Mod> { new Mod("my-mod", "my-mod") };
            var vm = new MetadataEditorViewModel(_db, _overrides, mods);
            vm.Category = "aircraft";

            // Act
            vm.Save();

            // Assert
            _overrides.GetOverride("my-mod", "category").Should().Be("aircraft");
        }

        [Fact]
        public void Save_PersistsIcaoAndLocationOverrides()
        {
            // Arrange
            var mods = new List<Mod> { new Mod("my-scenery", "my-scenery") };
            var vm = new MetadataEditorViewModel(_db, _overrides, mods);
            vm.Category = "scenery";
            vm.Icao = "kjfk";
            vm.Continent = "North America";
            vm.Country = "United States";

            // Act
            vm.Save();

            // Assert
            _overrides.GetOverride("my-scenery", "icao").Should().Be("KJFK");
            _overrides.GetOverride("my-scenery", "manual_continent").Should().Be("North America");
            _overrides.GetOverride("my-scenery", "manual_country").Should().Be("United States");
        }

        [Fact]
        public void CategoriesCollection_ContainsExpectedItems()
        {
            // Arrange
            var mods = new List<Mod>();
            var vm = new MetadataEditorViewModel(_db, _overrides, mods);

            // Assert
            vm.Categories.Should().Contain(new[] { "scenery", "aircraft", "livery" });
        }

        [Fact]
        public void MultiSelect_SharedCategory_PrePopulatesCategoryAndSavesOverridesToAllMods()
        {
            // Arrange: 3 aircraft mods selected together
            var mod1 = new Mod(@"C:\src\plane1", "plane1") { Category = "aircraft" };
            var mod2 = new Mod(@"C:\src\plane2", "plane2") { Category = "aircraft" };
            var mod3 = new Mod(@"C:\src\plane3", "plane3") { Category = "aircraft" };
            var mods = new List<Mod> { mod1, mod2, mod3 };

            var vm = new MetadataEditorViewModel(_db, _overrides, mods);

            // Category should default to the shared category ("aircraft") so Manufacturer field is visible in UI
            vm.Category.Should().Be("aircraft");

            // Act: user sets Manufacturer without touching Category dropdown
            vm.Manufacturer = "Cessna";
            vm.Save();

            // Assert: all 3 mods receive the Manufacturer override without forcing a redundant category override
            _overrides.GetOverride("plane1", "manufacturer").Should().Be("Cessna");
            _overrides.GetOverride("plane2", "manufacturer").Should().Be("Cessna");
            _overrides.GetOverride("plane3", "manufacturer").Should().Be("Cessna");
            _overrides.GetOverride("plane1", "category").Should().BeNull();
        }

        [Fact]
        public void MultiSelect_SharedSceneryCategory_SavesLocationOverridesToAllMods()
        {
            var mod1 = new Mod(@"C:\src\scenery1", "scenery1") { Category = "scenery" };
            var mod2 = new Mod(@"C:\src\scenery2", "scenery2") { Category = "scenery" };
            var mods = new List<Mod> { mod1, mod2 };

            var vm = new MetadataEditorViewModel(_db, _overrides, mods);
            vm.Category.Should().Be("scenery");

            vm.Continent = "Europe";
            vm.Country = "Germany";
            vm.Save();

            _overrides.GetOverride("scenery1", "manual_continent").Should().Be("Europe");
            _overrides.GetOverride("scenery2", "manual_continent").Should().Be("Europe");
            _overrides.GetOverride("scenery1", "manual_country").Should().Be("Germany");
            _overrides.GetOverride("scenery2", "manual_country").Should().Be("Germany");
        }
    }
}
