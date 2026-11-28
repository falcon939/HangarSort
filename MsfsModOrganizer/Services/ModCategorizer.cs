using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text.RegularExpressions;
using MsfsModOrganizer.Models;

namespace MsfsModOrganizer.Services
{
    public class ModCategorizer
    {
        private static readonly Regex[] LibraryRegexes = CompilePatterns(
            @"library", @"libraries", @"asset[_-]?pack", @"assetpack",
            @"model[_-]?lib", @"modellib", @"object[_-]?lib",
            @"animals?", @"dinosaurus", @"bridges?", @"boats?", @"props?"
        );

        private static readonly Regex[] AircraftRegexes = CompilePatterns(
            @"aircraft", @"plane", @"livery", @"liveries", @"paintkit",
            @"a\d{3}", @"b\d{3}", @"cessna", @"piper", @"cirrus",
            @"airbus", @"boeing", @"embraer", @"bombardier"
        );

        private static readonly Regex[] LiveryRegexes = CompilePatterns(
            @"livery", @"liveries", @"paint", @"skin", @"texture",
            @"repaint", @"color", @"colours"
        );

        private static readonly Regex[] IcaoRegexes =
        {
            new(@"\b([A-Z]{4})\b", RegexOptions.Compiled),
            new(@"^([A-Z]{4})[\s\-_]", RegexOptions.Compiled),
            new(@"[\s\-_]([A-Z]{4})$", RegexOptions.Compiled)
        };

        private static readonly HashSet<string> IgnoredIcaoCodes = new(StringComparer.OrdinalIgnoreCase)
        {
            "MSFS", "PACK", "FILE", "MEGA", "FULL", "LITE", "TRUE", "CORE", "BASE", "MODS"
        };

        private static Regex[] CompilePatterns(params string[] patterns) =>
            patterns.Select(p => new Regex(p, RegexOptions.Compiled | RegexOptions.IgnoreCase)).ToArray();

        private static readonly Dictionary<string, string> CITY_PATTERNS = new()
        {
            { "paris", "FR" }, { "london", "GB" }, { "tokyo", "JP" },
            { "new york", "US" }, { "rome", "IT" }, { "milan", "IT" },
            { "italy", "IT" }, { "italian", "IT" }, { "venice", "IT" },
            { "berlin", "DE" }, { "munich", "DE" }, { "frankfurt", "DE" },
            { "madrid", "ES" }, { "barcelona", "ES" }, { "zurich", "CH" },
            { "geneva", "CH" }, { "sydney", "AU" }, { "melbourne", "AU" },
            { "dubai", "AE" }, { "chicago", "US" }, { "los angeles", "US" },
            { "san francisco", "US" }, { "miami", "US" }, { "toronto", "CA" },
            { "vancouver", "CA" }
        };

        private readonly IModDatabase? _db;
        private readonly IFileSystem _fileSystem;

        public ModCategorizer(IModDatabase? db, IFileSystem? fileSystem = null)
        {
            _db = db;
            _fileSystem = fileSystem ?? new FileSystem();
        }

        public (string Category, Airport? LocationInfo) Categorize(Mod mod)
        {
            var modNameLower = mod.Name.ToLowerInvariant();
            
            if (!string.IsNullOrEmpty(mod.ContentType))
            {
                var ct = mod.ContentType.ToUpperInvariant();
                if (ct == "AIRCRAFT")
                {
                    if (IsTrueAircraft(mod.Path))
                    {
                        return ("aircraft", null);
                    }
                    else
                    {
                        mod.Warnings.Add("Manifest claimed AIRCRAFT, but deep check found LIVERY structure. Re-categorized.");
                        return ("livery", null);
                    }
                }
                if (ct == "LIVERY") return ("livery", null);
            }

            if (mod.ContentType?.ToUpperInvariant() == "SCENERY")
            {
                var titleLower = mod.Title?.ToLowerInvariant() ?? "";
                var combined = $"{modNameLower} {titleLower}";
                if (LibraryRegexes.Any(r => r.IsMatch(combined)))
                {
                    return ("library", null);
                }
            }

            if (!string.IsNullOrEmpty(mod.Title))
            {
                var airport = FindAirportInText(mod.Title);
                if (airport != null) return ("scenery", airport);

                var countryCode = FindCityCountryCode(mod.Title);
                if (countryCode != null) return ("scenery", CreateCityLocation(countryCode, mod.Title));
            }

            if (_db != null)
            {
                foreach (var code in mod.AirportCodes)
                {
                    var airport = _db.FindAirport(code) ?? _db.GuessAirportFromCode(code);
                    if (airport != null) return ("scenery", airport);
                }
            }

            var ap = FindAirportInText(mod.Name);
            if (ap != null) return ("scenery", ap);

            var cc = FindCityCountryCode(mod.Name);
            if (cc != null) return ("scenery", CreateCityLocation(cc, mod.Name));

            if (!string.IsNullOrEmpty(mod.ContentType))
            {
                var category = MapContentType(mod.ContentType);
                if (category == "scenery") return ("scenery", null);
                return (category, null);
            }

            if (LiveryRegexes.Any(r => r.IsMatch(modNameLower)))
                return ("livery", null);
            if (AircraftRegexes.Any(r => r.IsMatch(modNameLower)))
                return ("aircraft", null);

            return ("other", null);
        }

        private string MapContentType(string contentType)
        {
            return contentType.ToUpperInvariant() switch
            {
                "SCENERY" => "scenery",
                "AIRCRAFT" => "aircraft",
                "LIVERY" => "livery",
                "MISC" => "utility",
                "INSTRUMENT" => "utility",
                "MISSION" => "other",
                "CORE" => "other",
                _ => "other"
            };
        }

        private Airport? FindAirportInText(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;

            var textUpper = text.ToUpperInvariant();

            foreach (var regex in IcaoRegexes)
            {
                var matches = regex.Matches(textUpper);
                foreach (Match match in matches)
                {
                    var code = match.Groups[1].Value;
                    if (IgnoredIcaoCodes.Contains(code)) continue;
                    var airport = _db?.FindAirport(code) ?? _db?.GuessAirportFromCode(code);
                    if (airport != null) return airport;
                }
            }

            return null;
        }

        private string? FindCityCountryCode(string text)
        {
            var textLower = text.ToLowerInvariant();
            foreach (var kvp in CITY_PATTERNS)
            {
                if (textLower.Contains(kvp.Key)) return kvp.Value;
            }
            return null;
        }

        private Airport CreateCityLocation(string countryCode, string text)
        {
            return new Airport
            {
                Ident = "CITY",
                Name = text,
                Type = "City Pack",
                Continent = "",
                CountryCode = countryCode,
                RegionCode = "",
                Municipality = ""
            };
        }

        private bool IsTrueAircraft(string modPath)
        {
            if (string.IsNullOrEmpty(modPath) || !_fileSystem.Directory.Exists(modPath)) return true;

            var simObjectsDir = _fileSystem.Path.Combine(modPath, "SimObjects", "Airplanes");
            if (!_fileSystem.Directory.Exists(simObjectsDir)) return true;

            var msfs2024Indicators = new HashSet<string> { "common", "attachments", "presets" };

            foreach (var item in _fileSystem.Directory.GetDirectories(simObjectsDir))
            {
                bool hasPanel = false;
                bool hasSound = false;
                bool hasLargeModelFiles = false;
                bool hasMsfs2024Modular = false;

                foreach (var subItem in _fileSystem.Directory.GetDirectories(item))
                {
                    var folderName = _fileSystem.DirectoryInfo.New(subItem).Name.ToLowerInvariant();
                    if (msfs2024Indicators.Contains(folderName))
                    {
                        hasMsfs2024Modular = true;
                        break;
                    }

                    if (folderName.StartsWith("panel")) hasPanel = true;
                    else if (folderName.StartsWith("sound")) hasSound = true;
                    else if (folderName.StartsWith("model"))
                    {
                        foreach (var mf in _fileSystem.Directory.GetFiles(subItem))
                        {
                            var ext = _fileSystem.Path.GetExtension(mf).ToLowerInvariant();
                            var name = _fileSystem.Path.GetFileName(mf).ToLowerInvariant();
                            if ((ext == ".gltf" || ext == ".bin" || ext == ".xml") && name != "model.xml")
                            {
                                hasLargeModelFiles = true;
                                break;
                            }
                        }
                    }
                }

                if (hasPanel || hasSound || hasLargeModelFiles || hasMsfs2024Modular)
                    return true;
            }

            return false;
        }
    }
}
