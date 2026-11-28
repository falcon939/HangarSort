using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using CsvHelper;
using System.Globalization;
using MsfsModOrganizer.Models;
using Region = MsfsModOrganizer.Models.Region;

namespace MsfsModOrganizer.Services
{
    public class DatabaseDownloader
    {
        private const string BASE_URL = "https://davidmegginson.github.io/ourairports-data/";
        private static readonly Dictionary<string, string> FILES = new()
        {
            { "airports", "airports.csv" },
            { "countries", "countries.csv" },
            { "regions", "regions.csv" }
        };

        private static readonly HttpClient SharedHttpClient = new();

        private readonly string cacheDir;

        public DatabaseDownloader(string? cachePath = null)
        {
            cacheDir = cachePath ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".msfs_mod_organizer", "data");
            
            if (!Directory.Exists(cacheDir))
                Directory.CreateDirectory(cacheDir);
        }

        public string GetCachePath(string fileKey) => Path.Combine(cacheDir, FILES[fileKey]);

        public bool IsCached(string fileKey, int maxAgeDays = 30)
        {
            var path = GetCachePath(fileKey);
            if (!File.Exists(path)) return false;

            var fi = new FileInfo(path);
            var age = DateTime.Now - fi.LastWriteTime;
            return age.TotalDays < maxAgeDays;
        }

        public async Task<Dictionary<string, string>> EnsureDatabasesAsync(bool forceDownload = false, IProgress<string>? progress = null)
        {
            var paths = new Dictionary<string, string>();
            foreach (var kvp in FILES)
            {
                var cachePath = GetCachePath(kvp.Key);
                if (forceDownload || !IsCached(kvp.Key))
                {
                    var url = BASE_URL + kvp.Value;
                    try
                    {
                        progress?.Report($"Downloading {kvp.Value}...");
                        var data = await SharedHttpClient.GetByteArrayAsync(url);
                        await File.WriteAllBytesAsync(cachePath, data);
                    }
                    catch (Exception ex)
                    {
                        progress?.Report($"Error downloading {kvp.Value}: {ex.Message}");
                        if (!File.Exists(cachePath)) throw;
                    }
                }
                paths[kvp.Key] = cachePath;
            }
            return paths;
        }
    }

    public class ModDatabase : IModDatabase
    {
        private static readonly Dictionary<string, string> CONTINENTS = new()
        {
            { "AF", "Africa" }, { "AN", "Antarctica" }, { "AS", "Asia" },
            { "EU", "Europe" }, { "NA", "North America" }, { "OC", "Oceania" },
            { "SA", "South America" }
        };

        public Dictionary<string, Airport> Airports { get; } = new();
        public Dictionary<string, Country> Countries { get; } = new();
        public Dictionary<string, Region> Regions { get; } = new();

        private readonly Dictionary<string, string> icaoToIdent = new();
        private readonly Dictionary<string, string> iataToIdent = new();
        private readonly Dictionary<string, string> gpsToIdent = new();

        public ModDatabase(string airportsCsv, string countriesCsv, string regionsCsv)
        {
            LoadCountries(countriesCsv);
            LoadRegions(regionsCsv);
            LoadAirports(airportsCsv);
        }

        private static string GetFieldSafe(CsvReader csv, int index)
        {
            if (index < 0) return string.Empty;
            return csv.TryGetField<string>(index, out var value) && value != null ? value : string.Empty;
        }

        private void LoadCountries(string path)
        {
            try
            {
                using var reader = new StreamReader(path);
                using var csv = new CsvReader(reader, CultureInfo.InvariantCulture);
                if (!csv.Read() || !csv.ReadHeader()) return;

                int codeIdx = csv.GetFieldIndex("code", isTryGet: true);
                int nameIdx = csv.GetFieldIndex("name", isTryGet: true);
                int contIdx = csv.GetFieldIndex("continent", isTryGet: true);

                while (csv.Read())
                {
                    var code = GetFieldSafe(csv, codeIdx);
                    if (string.IsNullOrEmpty(code)) continue;

                    Countries[code] = new Country
                    {
                        Code = code,
                        Name = GetFieldSafe(csv, nameIdx),
                        Continent = GetFieldSafe(csv, contIdx)
                    };
                }
            }
            catch (Exception ex) { Console.WriteLine($"Error loading countries: {ex.Message}"); }
        }

        private void LoadRegions(string path)
        {
            try
            {
                using var reader = new StreamReader(path);
                using var csv = new CsvReader(reader, CultureInfo.InvariantCulture);
                if (!csv.Read() || !csv.ReadHeader()) return;

                int codeIdx = csv.GetFieldIndex("code", isTryGet: true);
                int nameIdx = csv.GetFieldIndex("name", isTryGet: true);
                int contIdx = csv.GetFieldIndex("continent", isTryGet: true);
                int countryIdx = csv.GetFieldIndex("iso_country", isTryGet: true);
                int localIdx = csv.GetFieldIndex("local_code", isTryGet: true);
                int wikiIdx = csv.GetFieldIndex("wikipedia_link", isTryGet: true);

                while (csv.Read())
                {
                    var code = GetFieldSafe(csv, codeIdx);
                    if (string.IsNullOrEmpty(code)) continue;

                    var name = GetFieldSafe(csv, nameIdx);
                    if (name == "(unassigned)") name = "General";

                    Regions[code] = new Region
                    {
                        Code = code,
                        Name = name,
                        Continent = GetFieldSafe(csv, contIdx),
                        IsoCountry = GetFieldSafe(csv, countryIdx),
                        LocalCode = GetFieldSafe(csv, localIdx),
                        WikipediaLink = GetFieldSafe(csv, wikiIdx)
                    };
                }
            }
            catch (Exception ex) { Console.WriteLine($"Error loading regions: {ex.Message}"); }
        }

        private void LoadAirports(string path)
        {
            try
            {
                using var reader = new StreamReader(path);
                using var csv = new CsvReader(reader, CultureInfo.InvariantCulture);
                if (!csv.Read() || !csv.ReadHeader()) return;

                int identIdx = csv.GetFieldIndex("ident", isTryGet: true);
                int nameIdx = csv.GetFieldIndex("name", isTryGet: true);
                int typeIdx = csv.GetFieldIndex("type", isTryGet: true);
                int latIdx = csv.GetFieldIndex("latitude_deg", isTryGet: true);
                int lonIdx = csv.GetFieldIndex("longitude_deg", isTryGet: true);
                int contIdx = csv.GetFieldIndex("continent", isTryGet: true);
                int countryIdx = csv.GetFieldIndex("iso_country", isTryGet: true);
                int regionIdx = csv.GetFieldIndex("iso_region", isTryGet: true);
                int muniIdx = csv.GetFieldIndex("municipality", isTryGet: true);
                int gpsIdx = csv.GetFieldIndex("gps_code", isTryGet: true);
                int iataIdx = csv.GetFieldIndex("iata_code", isTryGet: true);

                while (csv.Read())
                {
                    var ident = GetFieldSafe(csv, identIdx);
                    if (string.IsNullOrEmpty(ident)) continue;

                    var gpsCode = GetFieldSafe(csv, gpsIdx);
                    var iataCode = GetFieldSafe(csv, iataIdx);
                    double? lat = double.TryParse(GetFieldSafe(csv, latIdx), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedLat) ? parsedLat : null;
                    double? lon = double.TryParse(GetFieldSafe(csv, lonIdx), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedLon) ? parsedLon : null;

                    var airport = new Airport
                    {
                        Ident = ident,
                        Name = GetFieldSafe(csv, nameIdx),
                        Type = GetFieldSafe(csv, typeIdx),
                        Continent = GetFieldSafe(csv, contIdx),
                        CountryCode = GetFieldSafe(csv, countryIdx),
                        RegionCode = GetFieldSafe(csv, regionIdx),
                        Municipality = GetFieldSafe(csv, muniIdx),
                        Icao = gpsCode,
                        Iata = iataCode,
                        Gps = gpsCode,
                        Latitude = lat,
                        Longitude = lon
                    };

                    Airports[ident] = airport;
                    if (!string.IsNullOrEmpty(airport.Gps))
                    {
                        gpsToIdent[airport.Gps] = ident;
                        icaoToIdent[airport.Gps] = ident;
                    }
                    if (!string.IsNullOrEmpty(airport.Iata))
                    {
                        iataToIdent[airport.Iata] = ident;
                    }
                }
            }
            catch (Exception ex) { Console.WriteLine($"Error loading airports: {ex.Message}"); }
        }

        public Airport? FindAirport(string code)
        {
            code = code.ToUpperInvariant();
            if (Airports.TryGetValue(code, out var airport)) return airport;
            if (icaoToIdent.TryGetValue(code, out var identIcao) && Airports.TryGetValue(identIcao, out var airportIcao)) return airportIcao;
            if (iataToIdent.TryGetValue(code, out var identIata) && Airports.TryGetValue(identIata, out var airportIata)) return airportIata;
            return null;
        }

        public string GetCountryName(string code) => Countries.TryGetValue(code, out var c) ? c.Name : code;
        public string? GetRegionName(string code) => Regions.TryGetValue(code, out var r) ? r.Name : null;
        public string GetContinentName(string code) => CONTINENTS.TryGetValue(code, out var c) ? c : code;

        public Airport? GuessAirportFromCode(string code)
        {
            if (string.IsNullOrEmpty(code) || code.Length < 2) return null;

            var prefix2 = code.Substring(0, 2);
            var prefix1 = code.Substring(0, 1);

            var mappings = new Dictionary<string, (string Country, string Continent)>
            {
                {"ED", ("DE", "EU")}, {"ET", ("DE", "EU")}, {"EG", ("GB", "EU")},
                {"LF", ("FR", "EU")}, {"LI", ("IT", "EU")}, {"LE", ("ES", "EU")},
                {"LP", ("PT", "EU")}, {"LO", ("AT", "EU")}, {"LS", ("CH", "EU")},
                {"EB", ("BE", "EU")}, {"EH", ("NL", "EU")}, {"EK", ("DK", "EU")},
                {"EF", ("FI", "EU")}, {"EN", ("NO", "EU")}, {"ES", ("SE", "EU")},
                {"EL", ("LU", "EU")}, {"EI", ("IE", "EU")}, {"LG", ("GR", "EU")},
                {"LD", ("HR", "EU")}, {"LH", ("HU", "EU")}, {"LK", ("CZ", "EU")},
                {"LZ", ("SK", "EU")}, {"EP", ("PL", "EU")},
                {"C", ("CA", "NA")}, {"K", ("US", "NA")}, {"PA", ("US", "NA")},
                {"PH", ("US", "NA")}, {"MM", ("MX", "NA")},
                {"Y", ("AU", "OC")}, {"NZ", ("NZ", "OC")},
                {"RJ", ("JP", "AS")}, {"RO", ("JP", "AS")}, {"RK", ("KR", "AS")},
                {"Z", ("CN", "AS")}, {"V", ("IN", "AS")},
                {"SB", ("BR", "SA")}, {"SC", ("CL", "SA")}, {"SA", ("AR", "SA")},
                {"SP", ("PE", "SA")}, {"SK", ("CO", "SA")}
            };

            (string Country, string Continent)? match = null;
            if (mappings.TryGetValue(prefix2, out var match2)) match = match2;
            else if ((prefix1 == "K" || prefix1 == "C" || prefix1 == "Y" || prefix1 == "Z") && mappings.TryGetValue(prefix1, out var match1))
                match = match1;

            if (match.HasValue)
            {
                return new Airport
                {
                    Ident = code,
                    Name = $"Unknown Airport ({code})",
                    Type = "unknown",
                    Continent = match.Value.Continent,
                    CountryCode = match.Value.Country,
                    RegionCode = "",
                    Municipality = "",
                    Icao = code,
                    Iata = "",
                    Gps = code
                };
            }

            return null;
        }
    }
}
