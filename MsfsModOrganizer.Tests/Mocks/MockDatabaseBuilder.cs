using System;
using Moq;
using MsfsModOrganizer.Models;
using MsfsModOrganizer.Services;
using Region = MsfsModOrganizer.Models.Region;

namespace MsfsModOrganizer.Tests.Mocks
{
    /// <summary>
    /// Helper class to build and configure a mock IModDatabase for unit testing.
    /// This mirrors the Python MockDatabase used in the original test suite.
    /// </summary>
    public class MockDatabaseBuilder
    {
        private readonly Mock<IModDatabase> _mock = new();

        public IModDatabase Object => _mock.Object;
        public Mock<IModDatabase> Mock => _mock;

        public MockDatabaseBuilder SetupDefaults()
        {
            // Setup FindAirport
            _mock.Setup(db => db.FindAirport(It.IsAny<string>()))
                .Returns((string code) =>
                {
                    return code.ToUpperInvariant() switch
                    {
                        "KJFK" => new Airport { Ident = "KJFK", Name = "Kennedy", Type = "large_airport", Continent = "NA", CountryCode = "US", RegionCode = "US-NY", Municipality = "New York", Icao = "KJFK", Latitude = 40.6413, Longitude = -73.7781 },
                        "LSPK" => new Airport { Ident = "LSPK", Name = "Hasenstrick", Type = "small_airport", Continent = "EU", CountryCode = "CH", RegionCode = "CH-ZH", Municipality = "Hasenstrick", Icao = "LSPK", Latitude = 47.2833, Longitude = 8.8500 },
                        "EDSV" => new Airport { Ident = "DE-0047", Name = "Waechtersberg", Type = "small_airport", Continent = "EU", CountryCode = "DE", RegionCode = "DE-BW", Municipality = "Waechtersberg", Icao = "EDSV", Latitude = 48.6331, Longitude = 8.7589 },
                        "DE-0047" => new Airport { Ident = "DE-0047", Name = "Waechtersberg", Type = "small_airport", Continent = "EU", CountryCode = "DE", RegionCode = "DE-BW", Municipality = "Waechtersberg", Icao = "EDSV", Latitude = 48.6331, Longitude = 8.7589 },
                        _ => null
                    };
                });

            // Setup GetCountryName
            _mock.Setup(db => db.GetCountryName(It.IsAny<string>()))
                .Returns((string code) =>
                {
                    return code.ToUpperInvariant() switch
                    {
                        "US" => "United States",
                        "CH" => "Switzerland",
                        "DE" => "Germany",
                        "FR" => "France",
                        _ => code
                    };
                });

            // Setup GetContinentName
            _mock.Setup(db => db.GetContinentName(It.IsAny<string>()))
                .Returns((string code) =>
                {
                    return code.ToUpperInvariant() switch
                    {
                        "NA" => "North America",
                        "EU" => "Europe",
                        _ => code
                    };
                });

            // Setup GetRegionName
            _mock.Setup(db => db.GetRegionName(It.IsAny<string>()))
                .Returns((string code) =>
                {
                    return code.ToUpperInvariant() switch
                    {
                        "US-NY" => "New York",
                        "CH-ZH" => "Zurich",
                        _ => null
                    };
                });

            // Setup GuessAirportFromCode
            _mock.Setup(db => db.GuessAirportFromCode(It.IsAny<string>()))
                .Returns((string code) =>
                {
                    if (string.IsNullOrEmpty(code) || code.Length < 2) return null;
                    if (code.StartsWith("ED")) return new Airport { Ident = code, Name = $"Guessed ({code})", CountryCode = "DE", Continent = "EU" };
                    if (code.StartsWith("K")) return new Airport { Ident = code, Name = $"Guessed ({code})", CountryCode = "US", Continent = "NA" };
                    return null;
                });

            // Setup Collections
            _mock.SetupGet(db => db.Countries).Returns(new System.Collections.Generic.Dictionary<string, Country>
            {
                { "US", new Country { Code = "US", Name = "United States", Continent = "NA" } },
                { "CH", new Country { Code = "CH", Name = "Switzerland", Continent = "EU" } },
                { "DE", new Country { Code = "DE", Name = "Germany", Continent = "EU" } },
                { "FR", new Country { Code = "FR", Name = "France", Continent = "EU" } }
            });

            _mock.SetupGet(db => db.Regions).Returns(new System.Collections.Generic.Dictionary<string, Region>
            {
                { "US-NY", new Region { Code = "US-NY", Name = "New York", IsoCountry = "US" } },
                { "CH-ZH", new Region { Code = "CH-ZH", Name = "Zurich", IsoCountry = "CH" } },
                { "DE-BW", new Region { Code = "DE-BW", Name = "Baden-Wurttemberg", IsoCountry = "DE" } }
            });

            return this;
        }
    }
}
