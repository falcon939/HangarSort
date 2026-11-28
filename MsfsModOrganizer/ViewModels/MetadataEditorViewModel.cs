using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MsfsModOrganizer.Models;
using MsfsModOrganizer.Services;
using Region = MsfsModOrganizer.Models.Region;

namespace MsfsModOrganizer.ViewModels
{
    public partial class MetadataEditorViewModel : ObservableObject
    {
        private readonly IModDatabase _db;
        private readonly OverrideManager _overrides;
        private readonly List<Mod> _targetMods;

        [ObservableProperty]
        private string _modName = "";

        [ObservableProperty]
        private string _category = "scenery";

        [ObservableProperty]
        private string _manufacturer = "";

        [ObservableProperty]
        private string _icao = "";

        [ObservableProperty]
        private string _continent = "";

        [ObservableProperty]
        private string _country = "";

        [ObservableProperty]
        private string _region = "";

        [ObservableProperty]
        private bool _ignoreIcaoConflict = false;

        // Collections for dropdowns
        public List<string> Categories { get; } = new() { "", "scenery", "aircraft", "livery", "library", "utility", "other" };
        public ObservableCollection<string> Continents { get; } = new();
        public ObservableCollection<Country> Countries { get; } = new();
        public ObservableCollection<Region> Regions { get; } = new();

        private bool _categoryChanged;
        partial void OnCategoryChanged(string value) => _categoryChanged = true;

        private bool _manufacturerChanged;
        partial void OnManufacturerChanged(string value) => _manufacturerChanged = true;

        private bool _icaoChanged;
        partial void OnIcaoChanged(string value) => _icaoChanged = true;

        private bool _continentChanged;
        partial void OnContinentChanged(string value)
        {
            _continentChanged = true;
            UpdateCountries();
        }

        private bool _countryChanged;
        partial void OnCountryChanged(string value)
        {
            _countryChanged = true;
            UpdateRegions();
        }

        private bool _regionChanged;
        partial void OnRegionChanged(string value) => _regionChanged = true;

        private bool _ignoreIcaoConflictChanged;
        partial void OnIgnoreIcaoConflictChanged(bool value) => _ignoreIcaoConflictChanged = true;

        public MetadataEditorViewModel(IModDatabase db, OverrideManager overrides, List<Mod> mods)
        {
            _db = db;
            _overrides = overrides;
            _targetMods = mods;

            LoadContinents();

            if (mods.Count == 1)
            {
                var mod = mods[0];
                ModName = mod.Name;
                Category = mod.Category;
                Manufacturer = mod.Manufacturer;
                Icao = mod.AirportCodes.FirstOrDefault() ?? "";
                IgnoreIcaoConflict = mod.IgnoreIcaoConflict ||
                    string.Equals(_overrides.GetOverride(mod.Name, "ignore_icao_conflict"), "true", StringComparison.OrdinalIgnoreCase);
                
                // Load existing overrides if any
                Continent = _overrides.GetOverride(mod.Name, "manual_continent") ?? "";
                Country = _overrides.GetOverride(mod.Name, "manual_country") ?? "";
                Region = _overrides.GetOverride(mod.Name, "manual_region") ?? "";
            }
            else
            {
                ModName = $"{mods.Count} mods selected";
                var distinctCategories = mods
                    .Select(m => m.Category?.ToLowerInvariant() ?? "")
                    .Where(c => !string.IsNullOrEmpty(c))
                    .Distinct()
                    .ToList();

                Category = distinctCategories.Count == 1 ? distinctCategories[0] : "";
                Manufacturer = "";
                Icao = "";
                Continent = "";
                Country = "";
                Region = "";
                IgnoreIcaoConflict = mods.All(m => m.IgnoreIcaoConflict);
            }

            _categoryChanged = false;
            _manufacturerChanged = false;
            _icaoChanged = false;
            _continentChanged = false;
            _countryChanged = false;
            _regionChanged = false;
            _ignoreIcaoConflictChanged = false;
        }

        private void LoadContinents()
        {
            Continents.Clear();
            Continents.Add(""); // Default empty
            foreach (var c in new[] { "Africa", "Antarctica", "Asia", "Europe", "North America", "Oceania", "South America" })
            {
                Continents.Add(c);
            }
        }

        private void UpdateCountries()
        {
            Countries.Clear();
            if (string.IsNullOrEmpty(Continent)) return;

            // Find continent code from name
            var continentCode = Continent switch
            {
                "Africa" => "AF", "Antarctica" => "AN", "Asia" => "AS",
                "Europe" => "EU", "North America" => "NA", "Oceania" => "OC",
                "South America" => "SA", _ => ""
            };

            var filtered = _db.Countries.Values
                .Where(c => c.Continent == continentCode)
                .OrderBy(c => c.Name);

            foreach (var c in filtered) Countries.Add(c);
        }

        private void UpdateRegions()
        {
            Regions.Clear();
            if (string.IsNullOrEmpty(Country)) return;

            // Find country code from name (or if Country is already a code)
            var countryObj = _db.Countries.Values.FirstOrDefault(c => c.Name == Country || c.Code == Country);
            if (countryObj == null) return;

            var filtered = _db.Regions.Values
                .Where(r => r.IsoCountry == countryObj.Code)
                .OrderBy(r => r.Name);

            foreach (var r in filtered) Regions.Add(r);
        }

        [RelayCommand]
        public void AutoFillIcao()
        {
            if (string.IsNullOrWhiteSpace(Icao)) return;

            Icao = Icao.ToUpperInvariant(); // Ensure the typed input explicitly uppercases
            var airport = _db.FindAirport(Icao);
            if (airport == null)
            {
                airport = _db.GuessAirportFromCode(Icao);
            }

            if (airport != null)
            {
                Icao = airport.Ident; // Use official Ident if found
                Continent = _db.GetContinentName(airport.Continent);
                
                var country = _db.Countries.Values.FirstOrDefault(c => c.Code == airport.CountryCode);
                if (country != null)
                {
                    Country = country.Name;
                    
                    var region = _db.Regions.Values.FirstOrDefault(r => r.Code == airport.RegionCode);
                    if (region != null)
                    {
                        Region = region.Name;
                    }
                }
            }
        }

        public void Save()
        {
            bool isMulti = _targetMods.Count > 1;

            foreach (var mod in _targetMods)
            {
                if (!isMulti || _categoryChanged)
                {
                    _overrides.SetOverride(mod.Name, "category", Category, autoSave: false);
                }
                
                string activeCategory = isMulti && !_categoryChanged ? mod.Category : Category;

                if (activeCategory == "aircraft" || activeCategory == "livery")
                {
                    if (!isMulti || _manufacturerChanged)
                    {
                        _overrides.SetOverride(mod.Name, "manufacturer", Manufacturer, autoSave: false);
                    }
                }
                else if (activeCategory == "scenery")
                {
                    if (!isMulti || _icaoChanged)
                    {
                        _overrides.SetOverride(mod.Name, "icao", Icao?.ToUpperInvariant(), autoSave: false);
                    }
                    if (!isMulti || _continentChanged)
                    {
                        _overrides.SetOverride(mod.Name, "manual_continent", Continent, autoSave: false);
                    }
                    if (!isMulti || _countryChanged)
                    {
                        _overrides.SetOverride(mod.Name, "manual_country", Country, autoSave: false);
                    }
                    if (!isMulti || _regionChanged)
                    {
                        _overrides.SetOverride(mod.Name, "manual_region", Region, autoSave: false);
                    }
                    if (!isMulti || _ignoreIcaoConflictChanged)
                    {
                        _overrides.SetOverride(mod.Name, "ignore_icao_conflict", IgnoreIcaoConflict ? "true" : null, autoSave: false);
                        mod.IgnoreIcaoConflict = IgnoreIcaoConflict;
                    }
                }
            }
            _overrides.Save();
        }
    }
}
