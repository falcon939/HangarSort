using Xunit;
using FluentAssertions;
using MsfsModOrganizer.Models;
using MsfsModOrganizer.Services;
using MsfsModOrganizer.Tests.Mocks;
using System.IO.Abstractions.TestingHelpers;

namespace MsfsModOrganizer.Tests
{
    public class CategorizationTests
    {
        private readonly IModDatabase _db;
        private readonly MockFileSystem _fileSystem;
        private readonly ModCategorizer _sut;

        public CategorizationTests()
        {
            _db = new MockDatabaseBuilder().SetupDefaults().Object;
            _fileSystem = new MockFileSystem();
            _sut = new ModCategorizer(_db, _fileSystem);
        }

        [Fact]
        public void Categorize_AirportCodeInName_IdentifiedAsScenery()
        {
            // Arrange
            var mod = new Mod("KJFK-Kennedy", "KJFK-Kennedy");

            // Act
            var (category, location) = _sut.Categorize(mod);

            // Assert
            category.Should().Be("scenery");
            location.Should().NotBeNull();
            location!.Ident.Should().Be("KJFK");
        }

        [Fact]
        public void Categorize_AirportCodeInTitle_IdentifiedAsScenery()
        {
            // Arrange
            var mod = new Mod("mod-folder-123", "mod-folder-123")
            {
                Title = "LSPK Hasenstrick"
            };

            // Act
            var (category, location) = _sut.Categorize(mod);

            // Assert
            category.Should().Be("scenery");
            location.Should().NotBeNull();
            location!.Ident.Should().Be("LSPK");
        }

        [Fact]
        public void Categorize_CityPack_IdentifiedAsSceneryWithCityType()
        {
            // Arrange
            var mod = new Mod("landmarks-paris", "landmarks-paris")
            {
                Title = "Landmarks Paris City Pack"
            };

            // Act
            var (category, location) = _sut.Categorize(mod);

            // Assert
            category.Should().Be("scenery");
            location.Should().NotBeNull();
            location!.Type.Should().Be("City Pack");
            location!.CountryCode.Should().Be("FR");
        }

        [Fact]
        public void Categorize_ManifestContentType_ReturnsMappedCategory()
        {
            // Arrange
            var modAircraft = new Mod("my-plane", "my-plane") { ContentType = "AIRCRAFT" };
            var modLivery = new Mod("my-paint", "my-paint") { ContentType = "LIVERY" };

            // Act & Assert
            _sut.Categorize(modAircraft).Category.Should().Be("aircraft");
            _sut.Categorize(modLivery).Category.Should().Be("livery");
        }

        [Fact]
        public void Categorize_UnknownIcaoWithPrefix_GuessesLocation()
        {
            // Arrange
            var mod = new Mod("edaa-scenery", "edaa-scenery");

            // Act
            var (category, location) = _sut.Categorize(mod);

            // Assert
            category.Should().Be("scenery");
            location.Should().NotBeNull();
            location!.Ident.Should().Be("EDAA");
            location!.CountryCode.Should().Be("DE");
            location!.Continent.Should().Be("EU");
        }

        [Fact]
        public void Categorize_AircraftWithPanelDir_IdentifiedAsTrueAircraft()
        {
            // Arrange: build a realistic aircraft directory structure on mock filesystem
            var modPath = @"C:\mods\my-aircraft";
            _fileSystem.Directory.CreateDirectory(modPath);
            var airplanePath = _fileSystem.Path.Combine(modPath, "SimObjects", "Airplanes", "MyPlane");
            _fileSystem.Directory.CreateDirectory(_fileSystem.Path.Combine(airplanePath, "panel"));
            _fileSystem.Directory.CreateDirectory(_fileSystem.Path.Combine(airplanePath, "sound"));

            var mod = new Mod(modPath, "my-aircraft") { ContentType = "AIRCRAFT" };

            // Act
            var (category, _) = _sut.Categorize(mod);

            // Assert — should stay as aircraft (IsTrueAircraft returns true)
            category.Should().Be("aircraft");
        }

        [Fact]
        public void Categorize_AircraftWithoutPanelOrSound_ReclassifiedAsLivery()
        {
            // Arrange: aircraft structure with only texture folder (livery pattern)
            var modPath = @"C:\mods\my-livery";
            _fileSystem.Directory.CreateDirectory(modPath);
            var airplanePath = _fileSystem.Path.Combine(modPath, "SimObjects", "Airplanes", "MyPlane");
            _fileSystem.Directory.CreateDirectory(_fileSystem.Path.Combine(airplanePath, "texture"));

            var mod = new Mod(modPath, "my-livery") { ContentType = "AIRCRAFT" };

            // Act
            var (category, _) = _sut.Categorize(mod);

            // Assert — should be reclassified to livery (IsTrueAircraft returns false)
            category.Should().Be("livery");
        }

        [Fact]
        public void Categorize_AircraftWithMsfs2024ModularStructure_IdentifiedAsTrueAircraft()
        {
            // Arrange: MSFS 2024 modular structure with "common" folder
            var modPath = @"C:\mods\msfs2024-plane";
            _fileSystem.Directory.CreateDirectory(modPath);
            var airplanePath = _fileSystem.Path.Combine(modPath, "SimObjects", "Airplanes", "ModularPlane");
            _fileSystem.Directory.CreateDirectory(_fileSystem.Path.Combine(airplanePath, "common"));

            var mod = new Mod(modPath, "msfs2024-plane") { ContentType = "AIRCRAFT" };

            // Act
            var (category, _) = _sut.Categorize(mod);

            // Assert — MSFS 2024 modular indicators should identify as true aircraft
            category.Should().Be("aircraft");
        }

        [Fact]
        public void Categorize_WithNullDatabase_StillCategorizesBasedOnContentTypeAndPatterns()
        {
            // Arrange
            var sutNullDb = new ModCategorizer(null, _fileSystem);
            var modAircraft = new Mod("my-plane", "my-plane") { ContentType = "AIRCRAFT" };

            // Act
            var category = sutNullDb.Categorize(modAircraft).Category;

            // Assert
            category.Should().Be("aircraft");
        }
    }
}
