using System.IO;
using Xunit;
using FluentAssertions;
using MsfsModOrganizer.Services;

namespace MsfsModOrganizer.Tests
{
    public class ModDatabaseTests
    {
        [Fact]
        public void LoadRegions_UnassignedRegion_RenamedToGeneral()
        {
            // Arrange
            var countriesCsv = Path.GetTempFileName();
            var airportsCsv = Path.GetTempFileName();
            var regionsCsv = Path.GetTempFileName();

            try
            {
                File.WriteAllText(countriesCsv, "id,code,name,continent,wikipedia_link,keywords\n");
                File.WriteAllText(airportsCsv, "id,ident,type,name,latitude_deg,longitude_deg,elevation_ft,continent,iso_country,iso_region,municipality,scheduled_service,gps_code,iata_code,local_code,home_link,wikipedia_link,keywords\n");
                File.WriteAllText(regionsCsv, "id,code,local_code,name,continent,iso_country,wikipedia_link,keywords\n302811,AE-AZ,AZ,(unassigned),AS,AE,https://en.wikipedia.org/wiki/Abu_Dhabi,");

                // Act
                var db = new ModDatabase(airportsCsv, countriesCsv, regionsCsv);

                // Assert
                db.Regions.Should().ContainKey("AE-AZ");
                db.Regions["AE-AZ"].Name.Should().Be("General");
            }
            finally
            {
                if (File.Exists(countriesCsv)) File.Delete(countriesCsv);
                if (File.Exists(airportsCsv)) File.Delete(airportsCsv);
                if (File.Exists(regionsCsv)) File.Delete(regionsCsv);
            }
        }

        [Fact]
        public void LoadAirportsAndCountries_IndexedCsvLoader_ResolvesByIdentIcaoAndIata()
        {
            var countriesCsv = Path.GetTempFileName();
            var airportsCsv = Path.GetTempFileName();
            var regionsCsv = Path.GetTempFileName();

            try
            {
                File.WriteAllText(countriesCsv, "id,code,name,continent,wikipedia_link,keywords\n302755,US,United States,NA,,\n");
                File.WriteAllText(regionsCsv, "id,code,local_code,name,continent,iso_country,wikipedia_link,keywords\n306107,US-NY,NY,New York,NA,US,,\n");
                File.WriteAllText(airportsCsv,
                    "id,ident,type,name,latitude_deg,longitude_deg,elevation_ft,continent,iso_country,iso_region,municipality,scheduled_service,gps_code,iata_code,local_code,home_link,wikipedia_link,keywords\n" +
                    "3622,US-0001,large_airport,John F Kennedy International Airport,40.63,-73.77,13,NA,US,US-NY,New York,yes,KJFK,JFK,JFK,,,\n");

                var db = new ModDatabase(airportsCsv, countriesCsv, regionsCsv);

                db.GetCountryName("US").Should().Be("United States");
                db.GetRegionName("US-NY").Should().Be("New York");
                db.FindAirport("US-0001")!.Name.Should().Contain("Kennedy");
                db.FindAirport("KJFK")!.Ident.Should().Be("US-0001");
                db.FindAirport("jfk")!.Ident.Should().Be("US-0001");
            }
            finally
            {
                if (File.Exists(countriesCsv)) File.Delete(countriesCsv);
                if (File.Exists(airportsCsv)) File.Delete(airportsCsv);
                if (File.Exists(regionsCsv)) File.Delete(regionsCsv);
            }
        }
    }
}
