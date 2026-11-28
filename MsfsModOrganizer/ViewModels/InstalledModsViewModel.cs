using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MsfsModOrganizer.Controls;
using MsfsModOrganizer.Models;
using MsfsModOrganizer.Services;
using Region = MsfsModOrganizer.Models.Region;

namespace MsfsModOrganizer.ViewModels
{
    public partial class SceneryTreeNode : ObservableObject
    {
        public string Title { get; set; } = string.Empty;
        public string Subtitle { get; set; } = string.Empty;
        public string Badge { get; set; } = string.Empty;
        public string CountryCode { get; set; } = string.Empty;
        public Mod? Mod { get; set; }
        public double? Latitude { get; set; }
        public double? Longitude { get; set; }
        public ObservableCollection<SceneryTreeNode> Children { get; } = new();

        [ObservableProperty]
        private bool _isExpanded;

        [ObservableProperty]
        private bool _isSelected;

        [ObservableProperty]
        private bool? _isLinkedState = false;
    }

    public class MapAirportPin
    {
        public string Icao { get; set; } = string.Empty;
        public string AirportName { get; set; } = string.Empty;
        public string ModName { get; set; } = string.Empty;
        public string Version { get; set; } = string.Empty;
        public string Creator { get; set; } = string.Empty;
        public string ThumbnailPath { get; set; } = string.Empty;
        public bool HasThumbnail => !string.IsNullOrWhiteSpace(ThumbnailPath);
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public Mod Mod { get; set; } = null!;
        public List<Mod> Mods { get; set; } = new();
        public bool UseLinkerTint { get; set; }
        public int AddonCount => Mods.Count > 0 ? Mods.Count : (Mod != null ? 1 : 0);
        public bool IsMultiMod => AddonCount > 1;
        public bool HasConflict => Mods.Any(m => m.IsConflict) || (Mod?.IsConflict ?? false);
        public bool AnyLinked => Mods.Count > 0 ? Mods.Any(m => m.IsLinked) : (Mod?.IsLinked ?? false);
        public string PinLabel => IsMultiMod ? $"{Icao} ({AddonCount})" : Icao;
    }

    public sealed class StorageCategorySummary
    {
        public string CategoryLabel { get; init; } = string.Empty;
        public int AddonCount { get; init; }
        public long TotalBytes { get; init; }
        public double PercentOfTotal { get; init; }

        public string FormattedSize
        {
            get
            {
                if (TotalBytes <= 0) return "0 MB";
                double mb = TotalBytes / (1024.0 * 1024.0);
                if (mb < 1024) return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{mb:0.0} MB");
                return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{mb / 1024.0:0.00} GB");
            }
        }

        public string PercentDisplay => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{PercentOfTotal:0.0}%");
    }

    public partial class InstalledModsViewModel : ObservableObject
    {
        private string _targetDirectory;
        private IModDatabase? _db;
        private ModOrganizer _organizer;
        private readonly SettingsManager? _settings;
        private string? _communityPathOverride;

        public SettingsManager? Settings => _settings;
        public event EventHandler? LinksChanged;

        [ObservableProperty]
        private string _libraryCountBadge = "0";

        [ObservableProperty]
        private string _librarySummaryPill = "Loading library...";

        public string? ActiveCommunityPath => !string.IsNullOrWhiteSpace(_communityPathOverride)
            ? _communityPathOverride
            : _settings?.Current.CommunityPath;

        public bool IsCommunityConfigured =>
            !string.IsNullOrWhiteSpace(ActiveCommunityPath) &&
            !string.Equals(
                ActiveCommunityPath.TrimEnd('\\', '/'),
                _targetDirectory.TrimEnd('\\', '/'),
                StringComparison.OrdinalIgnoreCase);

        public void SetCommunityPathForTesting(string communityPath)
        {
            _communityPathOverride = communityPath;
            OnPropertyChanged(nameof(ActiveCommunityPath));
            OnPropertyChanged(nameof(IsCommunityConfigured));
        }

        [ObservableProperty]
        private ObservableCollection<LinkerPreset> _presets = new();

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasSelectedPreset))]
        private LinkerPreset? _selectedPreset;

        public bool HasSelectedPreset => SelectedPreset != null;

        [ObservableProperty]
        private string _newPresetName = "";

        [ObservableProperty]
        private BulkObservableCollection<Mod> _installedMods = new();

        [ObservableProperty]
        private ObservableCollection<SceneryTreeNode> _sceneryTree = new();

        [ObservableProperty]
        private ObservableCollection<MapAirportPin> _mapPins = new();

        [ObservableProperty]
        private ObservableCollection<StorageCategorySummary> _storageBreakdown = new();

        [ObservableProperty]
        private BulkObservableCollection<Mod> _topLargestMods = new();

        [ObservableProperty]
        private BulkObservableCollection<ModHistoryEntry> _historyEntries = new();

        [ObservableProperty]
        private string _storageHeadlineText = "0 addons • 0.00 GB total";

        [ObservableProperty]
        private string _historySearchQuery = "";

        [ObservableProperty]
        private string _searchQuery = "";

        [ObservableProperty]
        private string _categoryFilter = "All";

        [ObservableProperty]
        private string _simVersionFilter = "All";

        [ObservableProperty]
        private string _groupByMode = "None";

        public bool GroupConflicts
        {
            get => string.Equals(GroupByMode, "Conflicts", StringComparison.OrdinalIgnoreCase);
            set
            {
                if (value)
                {
                    GroupByMode = "Conflicts";
                }
                else if (string.Equals(GroupByMode, "Conflicts", StringComparison.OrdinalIgnoreCase))
                {
                    GroupByMode = "None";
                }
            }
        }

        [ObservableProperty]
        private string _statsText = "Loading installed mods...";

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsNotBusy))]
        private bool _isBusy = false;

        public bool IsNotBusy => !IsBusy;

        // Slippy Map State
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ZoomDisplay))]
        private double _mapZoom = 2.4;

        [ObservableProperty]
        private string _mapProvider = "OsmDark";

        public string ZoomDisplay => $"z{MapZoom:0.0}";

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasSelectedMod))]
        [NotifyPropertyChangedFor(nameof(CanOpenSelectedManual))]
        private Mod? _selectedMod;

        public bool HasSelectedMod => SelectedMod != null;
        public bool CanOpenSelectedManual => _selectedMods.Any(m => m.HasCompanionFiles);

        private readonly List<Mod> _selectedMods = new();
        private readonly ICollectionView _filteredModsView;
        private readonly ICollectionView _filteredHistoryView;
        public ICollectionView FilteredMods => _filteredModsView;
        public ICollectionView FilteredHistory => _filteredHistoryView;

        public InstalledModsViewModel(
            string targetDirectory,
            IModDatabase? db = null,
            ModOrganizer? organizer = null,
            SettingsManager? settings = null,
            bool autoLoad = true)
        {
            _targetDirectory = targetDirectory;
            _db = db;
            _organizer = organizer ?? new ModOrganizer(db ?? new EmptyModDatabase());
            _settings = settings;

            _filteredModsView = CollectionViewSource.GetDefaultView(InstalledMods);
            _filteredModsView.Filter = FilterMod;
            _filteredModsView.SortDescriptions.Add(new SortDescription(nameof(Mod.IsConflict), ListSortDirection.Descending));
            _filteredModsView.SortDescriptions.Add(new SortDescription(nameof(Mod.ConflictGroupKey), ListSortDirection.Ascending));
            _filteredModsView.SortDescriptions.Add(new SortDescription(nameof(Mod.HasWarnings), ListSortDirection.Descending));
            _filteredModsView.SortDescriptions.Add(new SortDescription(nameof(Mod.Name), ListSortDirection.Ascending));

            _filteredHistoryView = CollectionViewSource.GetDefaultView(HistoryEntries);
            _filteredHistoryView.Filter = FilterHistoryEntry;
            RefreshHistory();
            RefreshPresets();

            if (autoLoad)
            {
                _ = LoadModsInternalAsync(forceFullRescan: false);
            }
        }

        public Task RebindAndLoadAsync(string targetDirectory, IModDatabase? db, ModOrganizer organizer, bool forceFullRescan = false)
        {
            _targetDirectory = targetDirectory;
            _db = db;
            _organizer = organizer;
            OnPropertyChanged(nameof(ActiveCommunityPath));
            OnPropertyChanged(nameof(IsCommunityConfigured));
            RefreshPresets();
            return LoadModsInternalAsync(forceFullRescan);
        }

        partial void OnSearchQueryChanged(string value) => _filteredModsView.Refresh();
        partial void OnCategoryFilterChanged(string value) => _filteredModsView.Refresh();
        partial void OnSimVersionFilterChanged(string value) => _filteredModsView.Refresh();
        partial void OnHistorySearchQueryChanged(string value) => _filteredHistoryView.Refresh();

        private bool FilterHistoryEntry(object obj)
        {
            if (obj is not ModHistoryEntry entry) return false;
            if (string.IsNullOrWhiteSpace(HistorySearchQuery)) return true;
            var q = HistorySearchQuery.ToLowerInvariant();
            return entry.ModName.ToLowerInvariant().Contains(q) ||
                   entry.Action.ToLowerInvariant().Contains(q) ||
                   entry.Icao.ToLowerInvariant().Contains(q) ||
                   entry.Category.ToLowerInvariant().Contains(q) ||
                   entry.TargetPath.ToLowerInvariant().Contains(q);
        }

        partial void OnGroupByModeChanged(string value)
        {
            OnPropertyChanged(nameof(GroupConflicts));
            ApplyGrouping();
        }

        private void ApplyGrouping()
        {
            using (_filteredModsView.DeferRefresh())
            {
                _filteredModsView.GroupDescriptions.Clear();
                _filteredModsView.SortDescriptions.Clear();

                if (string.Equals(GroupByMode, "Type", StringComparison.OrdinalIgnoreCase))
                {
                    _filteredModsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(Mod.DisplayCategory)));
                    _filteredModsView.SortDescriptions.Add(new SortDescription(nameof(Mod.DisplayCategory), ListSortDirection.Ascending));
                }
                else if (string.Equals(GroupByMode, "Conflicts", StringComparison.OrdinalIgnoreCase))
                {
                    _filteredModsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(Mod.ConflictGroupHeader)));
                }

                _filteredModsView.SortDescriptions.Add(new SortDescription(nameof(Mod.IsConflict), ListSortDirection.Descending));
                _filteredModsView.SortDescriptions.Add(new SortDescription(nameof(Mod.ConflictGroupKey), ListSortDirection.Ascending));
                _filteredModsView.SortDescriptions.Add(new SortDescription(nameof(Mod.HasWarnings), ListSortDirection.Descending));
                _filteredModsView.SortDescriptions.Add(new SortDescription(nameof(Mod.Name), ListSortDirection.Ascending));
            }
        }

        public void UpdateSelection(System.Collections.IList? selectedItems)
        {
            _selectedMods.Clear();
            if (selectedItems != null)
            {
                foreach (var item in selectedItems)
                {
                    if (item is Mod m) _selectedMods.Add(m);
                }
            }
            SelectedMod = _selectedMods.FirstOrDefault();
            SelectedMod?.EnsureThumbnailResolved();
            OnPropertyChanged(nameof(CanOpenSelectedManual));
        }

        private List<Mod> ResolveTargets(object? parameter)
        {
            if (parameter is Mod m) return new List<Mod> { m };
            if (parameter is IEnumerable<Mod> modGroup) return modGroup.ToList();
            if (parameter is MapAirportPin pin) return pin.Mods.Count > 0 ? pin.Mods.ToList() : new List<Mod> { pin.Mod };
            if (parameter is SceneryTreeNode { Mod: not null } node) return new List<Mod> { node.Mod };
            if (parameter is System.Collections.IList list && list.Count > 0)
            {
                var typed = list.OfType<Mod>().ToList();
                return _selectedMods.Count > typed.Count ? _selectedMods.ToList() : typed;
            }
            return _selectedMods.ToList();
        }

        private bool FilterMod(object obj)
        {
            if (obj is not Mod mod) return false;

            if (SimVersionFilter != "All" && !string.Equals(mod.SimVersion, SimVersionFilter, StringComparison.OrdinalIgnoreCase))
                return false;

            if (CategoryFilter != "All")
            {
                if (CategoryFilter == "Linked (Active)") return mod.IsLinked && MatchesSearch(mod);
                if (CategoryFilter == "Unlinked (Disabled)") return !mod.IsLinked && MatchesSearch(mod);
                if (CategoryFilter == "Conflicts") return mod.IsConflict && MatchesSearch(mod);
                if (CategoryFilter == "Warnings") return mod.HasWarnings && MatchesSearch(mod);
                if (CategoryFilter == "Addons / Fixes") return mod.IgnoreIcaoConflict && MatchesSearch(mod);
                if (CategoryFilter == "Largest (>1 GB)") return mod.TotalPackageSizeBytes >= 1024L * 1024L * 1024L && MatchesSearch(mod);
                if (mod.Category != CategoryFilter.ToLowerInvariant()) return false;
            }

            return MatchesSearch(mod);
        }

        private bool MatchesSearch(Mod mod)
        {
            if (string.IsNullOrWhiteSpace(SearchQuery)) return true;
            var query = SearchQuery.ToLowerInvariant();
            return mod.Name.ToLowerInvariant().Contains(query) ||
                   mod.Title.ToLowerInvariant().Contains(query) ||
                   mod.Creator.ToLowerInvariant().Contains(query) ||
                   mod.Category.ToLowerInvariant().Contains(query) ||
                   mod.ConflictGroupKey.ToLowerInvariant().Contains(query) ||
                   mod.AirportCodes.Any(c => c.ToLowerInvariant().Contains(query)) ||
                   mod.RequiredByMods.Any(r => r.ToLowerInvariant().Contains(query));
        }

        [RelayCommand]
        public Task LoadModsAsync() => LoadModsInternalAsync(forceFullRescan: false);

        [RelayCommand]
        public Task ForceRescanAsync() => LoadModsInternalAsync(forceFullRescan: true);

        private async Task LoadModsInternalAsync(bool forceFullRescan)
        {
            if (string.IsNullOrWhiteSpace(_targetDirectory) || !Directory.Exists(_targetDirectory))
            {
                StatsText = "Target folder is not configured or does not exist.";
                return;
            }

            IsBusy = true;
            StatsText = forceFullRescan
                ? "Rescanning all installed mods from disk..."
                : "Loading installed mods...";
            InstalledMods.Clear();
            SceneryTree = new ObservableCollection<SceneryTreeNode>();
            MapPins = new ObservableCollection<MapAirportPin>();

            var (mods, treeNodes, pins) = await Task.Run(() =>
            {
                var cachedMods = _organizer.InstalledCache.GetInstalledMods(
                    _targetDirectory,
                    _db,
                    _organizer.Overrides,
                    forceFullRescan: forceFullRescan,
                    maxDepth: 6);

                var detector = new ConflictDetector(_db);
                detector.DetectConflicts(cachedMods);
                ModOrganizer.PopulateReverseDependencies(cachedMods);

                if (IsCommunityConfigured)
                {
                    _organizer.Linker.RefreshLinkStates(cachedMods, ActiveCommunityPath);
                }

                var builtTree = BuildSceneryHierarchy(cachedMods, out var builtPins);
                return (cachedMods, builtTree, builtPins);
            });

            // ReplaceAll fires a single Reset notification so 900+ mods sort & render in one pass!
            InstalledMods.ReplaceAll(mods);
            SceneryTree = new ObservableCollection<SceneryTreeNode>(treeNodes);
            RefreshTreeLinkStates();
            MapPins = new ObservableCollection<MapAirportPin>(pins);

            UpdateStorageBreakdown();
            RefreshHistory();
            UpdateStats();
            IsBusy = false;
        }

        public List<SceneryTreeNode> BuildSceneryHierarchy(
            List<Mod> allMods,
            out List<MapAirportPin> pins)
        {
            pins = new List<MapAirportPin>();
            var sceneryMods = allMods.Where(m => m.Category == "scenery").ToList();
            var pinsByAirportKey = new Dictionary<string, MapAirportPin>(StringComparer.OrdinalIgnoreCase);

            var continentBuckets = new SortedDictionary<string, SortedDictionary<string, SortedDictionary<string, List<(Mod Mod, Airport? Airport)>>>>(StringComparer.OrdinalIgnoreCase);

            foreach (var mod in sceneryMods)
            {
                Airport? loc = null;
                if (_db != null && mod.AirportCodes.Count > 0)
                {
                    loc = _db.FindAirport(mod.AirportCodes[0]) ?? _db.GuessAirportFromCode(mod.AirportCodes[0]);
                }

                string continent = "Unsorted";
                string country = "Unsorted";
                string region = "General";

                var manualCont = _organizer.Overrides.GetOverride(mod.Name, "manual_continent");
                var manualCountry = _organizer.Overrides.GetOverride(mod.Name, "manual_country");
                var manualRegion = _organizer.Overrides.GetOverride(mod.Name, "manual_region");

                if (loc != null)
                {
                    continent = _db != null && !string.IsNullOrEmpty(loc.Continent)
                        ? _db.GetContinentName(loc.Continent)
                        : (!string.IsNullOrEmpty(loc.Continent) ? loc.Continent : "Other");

                    if (loc.Type == "City Pack" && _db != null && _db.Countries.TryGetValue(loc.CountryCode, out var cityCountry))
                    {
                        continent = _db.GetContinentName(cityCountry.Continent);
                    }

                    country = _db != null && !string.IsNullOrEmpty(loc.CountryCode)
                        ? _db.GetCountryName(loc.CountryCode)
                        : (!string.IsNullOrEmpty(loc.CountryCode) ? loc.CountryCode : "Unknown");

                    bool useRegion = _settings?.Current.ShouldUseRegionSubfolder(loc.CountryCode, country) ?? true;
                    region = useRegion
                        ? ((_db != null && !string.IsNullOrEmpty(loc.RegionCode) ? _db.GetRegionName(loc.RegionCode) : null) ?? "General")
                        : string.Empty;

                    // Plot pins for every airport code this mod covers, grouping multiple mods at the same airport into one multi-addon pin!
                    var codesToPlot = mod.AirportCodes.Count > 0 ? mod.AirportCodes : new List<string> { loc.Ident };
                    foreach (var rawCode in codesToPlot)
                    {
                        var ap = (_db != null ? (_db.FindAirport(rawCode) ?? _db.GuessAirportFromCode(rawCode)) : null) ?? loc;
                        if (ap?.Latitude.HasValue == true && ap.Longitude.HasValue)
                        {
                            var icao = !string.IsNullOrEmpty(ap.Icao) ? ap.Icao : ap.Ident;
                            var pinKey = !string.IsNullOrEmpty(icao)
                                ? icao.ToUpperInvariant()
                                : $"{ap.Latitude.Value:F3},{ap.Longitude.Value:F3}";

                            if (!pinsByAirportKey.TryGetValue(pinKey, out var existingPin))
                            {
                                existingPin = new MapAirportPin
                                {
                                    Icao = icao,
                                    AirportName = ap.Name,
                                    ModName = mod.Name,
                                    Version = mod.PackageVersion,
                                    Creator = mod.Creator,
                                    ThumbnailPath = mod.ThumbnailPath,
                                    Latitude = ap.Latitude.Value,
                                    Longitude = ap.Longitude.Value,
                                    Mod = mod,
                                    Mods = new List<Mod> { mod },
                                    UseLinkerTint = IsCommunityConfigured
                                };
                                pinsByAirportKey[pinKey] = existingPin;
                                pins.Add(existingPin);
                            }
                            else if (!existingPin.Mods.Contains(mod))
                            {
                                existingPin.Mods.Add(mod);
                                // Prefer primary scenery (non-ignored-ICAO) as lead mod & thumbnail if first mod was a small fix without a thumbnail
                                existingPin.Mods.Sort((a, b) => a.IgnoreIcaoConflict.CompareTo(b.IgnoreIcaoConflict));
                                var lead = existingPin.Mods[0];
                                existingPin.Mod = lead;
                                existingPin.ModName = lead.Name;
                                existingPin.Version = lead.PackageVersion;
                                existingPin.Creator = lead.Creator;
                                if (string.IsNullOrWhiteSpace(existingPin.ThumbnailPath))
                                {
                                    existingPin.ThumbnailPath = existingPin.Mods.Select(m => m.ThumbnailPath).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)) ?? string.Empty;
                                }
                            }
                        }
                    }
                }

                if (!string.IsNullOrEmpty(manualCont)) continent = manualCont;
                if (!string.IsNullOrEmpty(manualCountry)) country = manualCountry;
                if (!string.IsNullOrEmpty(manualRegion)) region = manualRegion;

                if (!continentBuckets.TryGetValue(continent, out var countries))
                {
                    countries = new SortedDictionary<string, SortedDictionary<string, List<(Mod, Airport?)>>>(StringComparer.OrdinalIgnoreCase);
                    continentBuckets[continent] = countries;
                }
                if (!countries.TryGetValue(country, out var regions))
                {
                    regions = new SortedDictionary<string, List<(Mod, Airport?)>>(StringComparer.OrdinalIgnoreCase);
                    countries[country] = regions;
                }
                if (!regions.TryGetValue(region, out var items))
                {
                    items = new List<(Mod, Airport?)>();
                    regions[region] = items;
                }
                items.Add((mod, loc));
            }

            var rootNodes = new List<SceneryTreeNode>();
            foreach (var (contName, countries) in continentBuckets)
            {
                int contCount = countries.Values.Sum(r => r.Values.Sum(l => l.Count));
                var contNode = new SceneryTreeNode { Title = contName, Badge = $"{contCount}" };

                foreach (var (countryName, regions) in countries)
                {
                    int countryCount = regions.Values.Sum(l => l.Count);
                    var countryIso = regions.Values
                        .SelectMany(l => l)
                        .Select(e => e.Airport?.CountryCode ?? e.Mod.CountryCode)
                        .FirstOrDefault(cc => !string.IsNullOrWhiteSpace(cc)) ?? string.Empty;
                    var countryNode = new SceneryTreeNode
                    {
                        Title = countryName,
                        Badge = $"{countryCount}",
                        CountryCode = countryIso.ToUpperInvariant()
                    };

                    foreach (var (regionName, modEntries) in regions)
                    {
                        var parentBucket = string.IsNullOrEmpty(regionName)
                            ? countryNode
                            : new SceneryTreeNode { Title = regionName, Badge = $"{modEntries.Count}" };

                        foreach (var (mod, ap) in modEntries
                            .OrderBy(e => e.Mod.PrimaryAirportCode)
                            .ThenBy(e => e.Mod.IgnoreIcaoConflict)
                            .ThenBy(e => e.Mod.Name))
                        {
                            var code = !string.IsNullOrEmpty(mod.CompactAirportCodeLabel) ? $"[{mod.CompactAirportCodeLabel}] " : "";
                            var apTitle = ap != null && !string.IsNullOrEmpty(ap.Name) ? ap.Name : mod.Title;
                            var leafIso = ap?.CountryCode ?? mod.CountryCode;
                            if (string.IsNullOrWhiteSpace(mod.CountryCode) && !string.IsNullOrWhiteSpace(leafIso))
                            {
                                mod.CountryCode = leafIso.ToUpperInvariant();
                                mod.CountryName = _db != null ? _db.GetCountryName(leafIso) : countryName;
                            }
                            parentBucket.Children.Add(new SceneryTreeNode
                            {
                                Title = $"{code}{mod.Name}",
                                Subtitle = apTitle,
                                Badge = $"v{mod.PackageVersion}",
                                CountryCode = leafIso?.ToUpperInvariant() ?? string.Empty,
                                Mod = mod,
                                Latitude = ap?.Latitude,
                                Longitude = ap?.Longitude
                            });
                        }

                        if (!ReferenceEquals(parentBucket, countryNode))
                        {
                            countryNode.Children.Add(parentBucket);
                        }
                    }
                    contNode.Children.Add(countryNode);
                }
                rootNodes.Add(contNode);
            }

            return rootNodes;
        }

        private void UpdateStats()
        {
            if (InstalledMods.Count == 0)
            {
                LibraryCountBadge = "0";
                LibrarySummaryPill = "0 installed addons";
                StatsText = "No installed mods found.";
                return;
            }

            int conflicts = InstalledMods.Count(m => m.IsConflict);
            int addonFixes = InstalledMods.Count(m => m.IgnoreIcaoConflict);
            int warnings = InstalledMods.Count(m => m.HasWarnings);
            int aircraft = InstalledMods.Count(m => m.Category == "aircraft");
            int scenery = InstalledMods.Count(m => m.Category == "scenery");
            int liveries = InstalledMods.Count(m => m.Category == "livery");
            int libraries = InstalledMods.Count(m => m.Category == "library");
            int linkedCount = InstalledMods.Count(m => m.IsLinked);
            long totalBytes = InstalledMods.Sum(m => m.TotalPackageSizeBytes);
            double totalGb = totalBytes / (1024.0 * 1024.0 * 1024.0);

            LibraryCountBadge = InstalledMods.Count.ToString();
            LibrarySummaryPill = IsCommunityConfigured
                ? $"{linkedCount} / {InstalledMods.Count} Linked  •  {totalGb:0.0} GB"
                : $"{InstalledMods.Count} Installed  •  {totalGb:0.0} GB";

            string linkedSegment = IsCommunityConfigured ? $"  •  Linked in Community: {linkedCount}/{InstalledMods.Count}" : string.Empty;
            StatsText = $"Installed: {InstalledMods.Count} ({totalGb:0.0} GB){linkedSegment}  •  Conflicts: {conflicts}  •  Addons/Fixes: {addonFixes}  •  Warnings: {warnings}  •  Scenery: {scenery}  •  Aircraft: {aircraft}  •  Liveries: {liveries}  •  Libraries: {libraries}";
        }

        public void RefreshTreeLinkStates()
        {
            static bool? ComputeState(SceneryTreeNode node)
            {
                if (node.Mod != null && node.Children.Count == 0)
                {
                    node.IsLinkedState = node.Mod.IsLinked;
                    return node.IsLinkedState;
                }

                if (node.Children.Count == 0)
                {
                    node.IsLinkedState = false;
                    return false;
                }

                bool anyTrue = false;
                bool anyFalse = false;
                bool anyNull = false;

                foreach (var child in node.Children)
                {
                    var childState = ComputeState(child);
                    if (childState == null) anyNull = true;
                    else if (childState == true) anyTrue = true;
                    else anyFalse = true;
                }

                bool? result = (anyNull || (anyTrue && anyFalse))
                    ? null
                    : (anyTrue ? true : false);
                node.IsLinkedState = result;
                return result;
            }

            foreach (var root in SceneryTree)
            {
                ComputeState(root);
            }
        }

        private static void CollectLeafMods(SceneryTreeNode node, List<Mod> bucket)
        {
            if (node.Mod != null) bucket.Add(node.Mod);
            foreach (var child in node.Children) CollectLeafMods(child, bucket);
        }

        private bool EnsureCommunityConfiguredWithPrompt()
        {
            if (IsCommunityConfigured) return true;

            System.Windows.MessageBox.Show(
                "Configure your MSFS Community folder in Settings (or in the Main sidebar) first.\n\nNote: Your Community folder must be separate from your Target Addons Storage folder so HangarSort can create lightweight junctions inside Community.",
                "MSFS Community Folder Required",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
            return false;
        }

        private void NotifyLinksUpdated(string statusMessage)
        {
            foreach (var p in MapPins) p.UseLinkerTint = IsCommunityConfigured;
            RefreshTreeLinkStates();
            if (CategoryFilter == "Linked (Active)" || CategoryFilter == "Unlinked (Disabled)")
            {
                _filteredModsView.Refresh();
            }
            UpdateStats();
            StatsText = statusMessage;
            LinksChanged?.Invoke(this, EventArgs.Empty);
        }

        [RelayCommand]
        public void ToggleModLink(Mod? mod)
        {
            if (mod == null) return;
            if (!EnsureCommunityConfiguredWithPrompt()) return;

            var (ok, msg) = mod.IsLinked
                ? _organizer.Linker.UnlinkMod(mod, ActiveCommunityPath)
                : _organizer.Linker.LinkMod(mod, ActiveCommunityPath);

            NotifyLinksUpdated(msg);
            if (!ok)
            {
                System.Windows.MessageBox.Show(msg, "Community Linker", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
            }
        }

        [RelayCommand]
        public void ToggleTreeNodeLink(SceneryTreeNode? node)
        {
            if (node == null) return;
            if (!EnsureCommunityConfiguredWithPrompt()) return;

            var leafMods = new List<Mod>();
            CollectLeafMods(node, leafMods);
            if (leafMods.Count == 0) return;

            bool shouldLink = !leafMods.All(m => m.IsLinked);
            int changed = 0;
            foreach (var mod in leafMods)
            {
                if (shouldLink && !mod.IsLinked)
                {
                    if (_organizer.Linker.LinkMod(mod, ActiveCommunityPath).Success) changed++;
                }
                else if (!shouldLink && mod.IsLinked)
                {
                    if (_organizer.Linker.UnlinkMod(mod, ActiveCommunityPath).Success) changed++;
                }
            }

            string verb = shouldLink ? "Linked" : "Unlinked";
            NotifyLinksUpdated($"{verb} {changed} scenery addon(s) under '{node.Title}'.");
        }

        [RelayCommand]
        public void LinkSelected(object? parameter)
        {
            if (!EnsureCommunityConfiguredWithPrompt()) return;
            var targets = ResolveTargets(parameter);
            if (targets.Count == 0) return;

            int linked = 0, skipped = 0;
            foreach (var mod in targets)
            {
                if (mod.IsLinked) continue;
                if (_organizer.Linker.LinkMod(mod, ActiveCommunityPath).Success) linked++;
                else skipped++;
            }
            NotifyLinksUpdated(skipped > 0
                ? $"Linked {linked} addon(s) into Community ({skipped} skipped — real folder with same name exists)."
                : $"Linked {linked} selected addon(s) into MSFS Community.");
        }

        [RelayCommand]
        public void UnlinkSelected(object? parameter)
        {
            if (!EnsureCommunityConfiguredWithPrompt()) return;
            var targets = ResolveTargets(parameter);
            if (targets.Count == 0) return;

            int unlinked = 0;
            foreach (var mod in targets)
            {
                if (!mod.IsLinked) continue;
                if (_organizer.Linker.UnlinkMod(mod, ActiveCommunityPath).Success) unlinked++;
            }
            NotifyLinksUpdated($"Unlinked {unlinked} selected addon(s) from MSFS Community.");
        }

        [RelayCommand]
        public void LinkAllFiltered()
        {
            if (!EnsureCommunityConfiguredWithPrompt()) return;
            var targets = _filteredModsView.Cast<Mod>().ToList();
            int linked = 0;
            foreach (var mod in targets)
            {
                if (!mod.IsLinked && _organizer.Linker.LinkMod(mod, ActiveCommunityPath).Success)
                    linked++;
            }
            NotifyLinksUpdated($"Linked {linked} filtered addon(s) into MSFS Community.");
        }

        [RelayCommand]
        public void UnlinkAllFiltered()
        {
            if (!EnsureCommunityConfiguredWithPrompt()) return;
            var targets = _filteredModsView.Cast<Mod>().ToList();
            int unlinked = 0;
            foreach (var mod in targets)
            {
                if (mod.IsLinked && _organizer.Linker.UnlinkMod(mod, ActiveCommunityPath).Success)
                    unlinked++;
            }
            NotifyLinksUpdated($"Unlinked {unlinked} filtered addon(s) from MSFS Community.");
        }

        [RelayCommand]
        public void CleanBrokenLinks()
        {
            if (!EnsureCommunityConfiguredWithPrompt()) return;
            int cleaned = _organizer.Linker.CleanBrokenLinks(ActiveCommunityPath);
            NotifyLinksUpdated(cleaned > 0
                ? $"Cleaned {cleaned} broken/dead symlink(s) from MSFS Community."
                : "MSFS Community folder has 0 broken links.");
        }

        public void RefreshPresets()
        {
            var list = _organizer.Linker.GetPresets();
            Presets = new ObservableCollection<LinkerPreset>(list);
            SelectedPreset = Presets.FirstOrDefault();
        }

        [RelayCommand]
        public void SaveCurrentAsPreset()
        {
            if (string.IsNullOrWhiteSpace(NewPresetName))
            {
                StatsText = "Enter a preset name first (e.g. 'Europe VFR' or 'Airliners') to save active links.";
                return;
            }

            var activeNames = InstalledMods.Where(m => m.IsLinked).Select(m => m.Name).ToList();
            var savedName = NewPresetName.Trim();
            _organizer.Linker.SavePreset(savedName, activeNames);
            NewPresetName = string.Empty;
            RefreshPresets();
            SelectedPreset = Presets.FirstOrDefault(p => string.Equals(p.Name, savedName, StringComparison.OrdinalIgnoreCase));
            StatsText = $"Saved preset '{savedName}' ({activeNames.Count} linked addon(s)).";
        }

        [RelayCommand]
        public void ApplySelectedPreset()
        {
            if (SelectedPreset == null) return;
            if (!EnsureCommunityConfiguredWithPrompt()) return;

            var (linked, unlinked, errors) = _organizer.Linker.ApplyPreset(SelectedPreset, InstalledMods, ActiveCommunityPath);
            NotifyLinksUpdated($"Applied preset '{SelectedPreset.Name}' (+{linked} linked, −{unlinked} unlinked{(errors > 0 ? $", {errors} skipped" : "")}).");
        }

        [RelayCommand]
        public void DeleteSelectedPreset()
        {
            if (SelectedPreset == null) return;
            var name = SelectedPreset.Name;
            _organizer.Linker.DeletePreset(name);
            RefreshPresets();
            StatsText = $"Deleted preset '{name}'.";
        }

        public void UpdateStorageBreakdown()
        {
            long totalBytes = Math.Max(0, InstalledMods.Sum(m => m.TotalPackageSizeBytes));
            double totalGb = totalBytes / (1024.0 * 1024.0 * 1024.0);
            StorageHeadlineText = $"{InstalledMods.Count} installed addons  •  {totalGb:0.00} GB total disk usage";

            (string Key, string Label)[] categories =
            {
                ("scenery", "Scenery & Airports"),
                ("aircraft", "Aircraft"),
                ("livery", "Liveries"),
                ("library", "Scenery Libraries"),
                ("utility", "Utilities"),
                ("other", "Other Packages")
            };

            var summaries = new List<StorageCategorySummary>();
            foreach (var (key, label) in categories)
            {
                var catMods = InstalledMods.Where(m => m.Category == key).ToList();
                if (catMods.Count == 0) continue;
                long catBytes = catMods.Sum(m => m.TotalPackageSizeBytes);
                double pct = totalBytes > 0 ? (catBytes * 100.0 / totalBytes) : 0.0;
                summaries.Add(new StorageCategorySummary
                {
                    CategoryLabel = label,
                    AddonCount = catMods.Count,
                    TotalBytes = catBytes,
                    PercentOfTotal = pct
                });
            }

            StorageBreakdown = new ObservableCollection<StorageCategorySummary>(
                summaries.OrderByDescending(s => s.TotalBytes));

            TopLargestMods.ReplaceAll(
                InstalledMods
                    .OrderByDescending(m => m.TotalPackageSizeBytes)
                    .Take(30));
        }

        [RelayCommand]
        public void RefreshHistory()
        {
            HistoryEntries.ReplaceAll(_organizer.HistoryLog.GetEntries());
        }

        [RelayCommand]
        public void ClearHistory()
        {
            if (HistoryEntries.Count == 0) return;
            if (System.Windows.MessageBox.Show(
                "Clear all recorded install/update/uninstall history entries?",
                "Clear History",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes)
            {
                return;
            }

            _organizer.HistoryLog.Clear();
            HistoryEntries.Clear();
            StatsText = "Install & update history cleared.";
        }

        [RelayCommand]
        public void ExportAddonList()
        {
            var modsToExport = _filteredModsView.Cast<Mod>().ToList();
            if (modsToExport.Count == 0)
            {
                StatsText = "No addons match the current filter to export.";
                return;
            }

            using var dialog = new System.Windows.Forms.SaveFileDialog
            {
                Title = "Export Installed Addons List",
                Filter = "CSV Spreadsheet (*.csv)|*.csv|Markdown Report (*.md)|*.md",
                FileName = $"HangarSort_Addons_{DateTime.Now:yyyyMMdd}"
            };

            if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;

            try
            {
                int exported = dialog.FileName.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
                    ? ModListExporter.ExportToMarkdown(modsToExport, dialog.FileName)
                    : ModListExporter.ExportToCsv(modsToExport, dialog.FileName);

                StatsText = $"Exported {exported} addon(s) to {Path.GetFileName(dialog.FileName)}.";
            }
            catch (Exception ex)
            {
                StatsText = $"Export failed: {ex.Message}";
            }
        }

        [RelayCommand]
        public void ClearSceneryIndexes()
        {
            if (SceneryCacheCleaner.IsSimulatorRunning())
            {
                System.Windows.MessageBox.Show(
                    "Microsoft Flight Simulator is currently running.\n\nPlease close MSFS before clearing SceneryIndexes.",
                    "Simulator Running",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
                return;
            }

            var locations = SceneryCacheCleaner.DiscoverSceneryIndexFolders();
            int totalFiles = locations.Sum(l => l.IndexFileCount);
            if (locations.Count == 0 || totalFiles == 0)
            {
                System.Windows.MessageBox.Show(
                    "No MSFS SceneryIndexes (.dat) cache files were found — your scenery cache is already clean.",
                    "Scenery Cache Clean",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Information);
                return;
            }

            var summaryLines = string.Join("\n", locations.Select(l => $"• {l.SimLabel}: {l.IndexFileCount} index file(s) ({l.FormattedSize})"));
            if (System.Windows.MessageBox.Show(
                $"Clear cached MSFS SceneryIndexes?\n\n{summaryLines}\n\nMSFS will automatically rebuild clean scenery indexes on next startup.",
                "Clear MSFS SceneryIndexes",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes)
            {
                return;
            }

            var (deleted, freedBytes) = SceneryCacheCleaner.ClearSceneryIndexes(locations);
            StatsText = $"Cleared {deleted} MSFS SceneryIndexes file(s) ({freedBytes / 1024.0:0.0} KB freed).";
        }

        [RelayCommand]
        public void ToggleIgnoreIcaoConflict(object? parameter)
        {
            var targets = ResolveTargets(parameter);
            if (targets.Count == 0) return;

            bool enableIgnore = !targets.All(m => m.IgnoreIcaoConflict);
            _organizer.SetIgnoreIcaoConflict(targets, enableIgnore);

            var detector = new ConflictDetector(_db);
            detector.DetectConflicts(InstalledMods.ToList());
            _filteredModsView.Refresh();
            UpdateStats();

            StatsText = enableIgnore
                ? $"Marked {targets.Count} mod(s) as Scenery Addon / Fix — ICAO overlap conflicts cleared."
                : $"Re-enabled ICAO conflict checks for {targets.Count} mod(s).";
        }

        [RelayCommand]
        public async Task EditAndResortAsync(object? parameter)
        {
            if (_db == null) return;
            var targets = ResolveTargets(parameter);
            if (targets.Count == 0) return;

            var vm = new MetadataEditorViewModel(_db, _organizer.Overrides, targets);
            var editor = new MetadataEditorWindow(vm)
            {
                Owner = System.Windows.Application.Current?.Windows.OfType<System.Windows.Window>().FirstOrDefault(w => w.IsActive)
            };

            if (editor.ShowDialog() == true)
            {
                IsBusy = true;
                int relocated = 0;
                await Task.Run(() =>
                {
                    _organizer.ReAnalyzeMods(targets, InstalledMods.ToList(), _targetDirectory);
                    foreach (var mod in targets)
                    {
                        if (!string.IsNullOrEmpty(mod.TargetPath) &&
                            !string.Equals(Path.GetFullPath(mod.Path), Path.GetFullPath(mod.TargetPath), StringComparison.OrdinalIgnoreCase) &&
                            !Directory.Exists(mod.TargetPath))
                        {
                            bool wasLinked = IsCommunityConfigured && mod.IsLinked;
                            if (wasLinked) _organizer.Linker.UnlinkMod(mod, ActiveCommunityPath);

                            var oldDir = Path.GetDirectoryName(mod.Path);
                            var newParent = Path.GetDirectoryName(mod.TargetPath);
                            if (!string.IsNullOrEmpty(newParent)) Directory.CreateDirectory(newParent);
                            _organizer.MoveDirectorySafe(mod.Path, mod.TargetPath);
                            mod.Path = mod.TargetPath;
                            relocated++;

                            if (wasLinked) _organizer.Linker.LinkMod(mod, ActiveCommunityPath);

                            while (!string.IsNullOrEmpty(oldDir) &&
                                   oldDir.Length > _targetDirectory.Length &&
                                   Directory.Exists(oldDir) &&
                                   Directory.GetFileSystemEntries(oldDir).Length == 0)
                            {
                                Directory.Delete(oldDir);
                                oldDir = Path.GetDirectoryName(oldDir);
                            }
                        }
                    }
                    if (relocated > 0)
                    {
                        _organizer.InstalledCache.Invalidate();
                    }
                });
                IsBusy = false;

                await LoadModsInternalAsync(forceFullRescan: false);
                if (relocated > 0)
                {
                    StatsText = $"Re-sorted and relocated {relocated} installed mod(s) to their updated folders.";
                }
            }
        }

        [RelayCommand]
        public async Task RebuildLayoutAsync(object? parameter)
        {
            var targets = ResolveTargets(parameter);
            if (targets.Count == 0) return;

            IsBusy = true;
            int files = 0;
            await Task.Run(() =>
            {
                foreach (var mod in targets)
                {
                    files += _organizer.RebuildModLayout(mod);
                }
            });
            _filteredModsView.Refresh();
            UpdateStats();
            IsBusy = false;
            StatsText = $"Rebuilt layout.json for {targets.Count} mod(s) ({files} VFS files indexed).";
        }

        [RelayCommand]
        public async Task UninstallModAsync(object? parameter)
        {
            var targets = ResolveTargets(parameter);
            if (targets.Count == 0) return;

            string label = targets.Count == 1
                ? $"Uninstall '{targets[0].Name}' from your Target folder?"
                : $"Uninstall {targets.Count} selected mods from your Target folder?";

            var targetNames = new HashSet<string>(targets.Select(t => t.Name), StringComparer.OrdinalIgnoreCase);
            var impactedLines = new List<string>();
            foreach (var t in targets)
            {
                var externalDependents = t.RequiredByMods.Where(r => !targetNames.Contains(r)).ToList();
                if (externalDependents.Count > 0)
                {
                    var sample = string.Join(", ", externalDependents.Take(5));
                    var more = externalDependents.Count > 5 ? $" (+{externalDependents.Count - 5} more)" : string.Empty;
                    impactedLines.Add($"• '{t.Name}' is required by {externalDependents.Count} installed addon(s): {sample}{more}");
                }
            }

            string depWarning = impactedLines.Count > 0
                ? $"\n\nWARNING — Active Library Dependencies:\n{string.Join("\n", impactedLines)}"
                : string.Empty;

            if (System.Windows.MessageBox.Show(
                $"{label}{depWarning}\n\n(Items are sent to the Windows Recycle Bin when enabled in Settings.)",
                "Confirm Uninstall",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Warning) != System.Windows.MessageBoxResult.Yes)
            {
                return;
            }

            IsBusy = true;
            await Task.Run(() =>
            {
                var uninstallEntries = new List<ModHistoryEntry>();
                foreach (var mod in targets)
                {
                    if (!string.IsNullOrEmpty(mod.Path) && Directory.Exists(mod.Path))
                    {
                        if (IsCommunityConfigured)
                        {
                            _organizer.Linker.UnlinkMod(mod, ActiveCommunityPath);
                        }

                        var parent = Path.GetDirectoryName(mod.Path);
                        _organizer.DeleteDirectorySafe(mod.Path, allowRecycleBin: true);
                        uninstallEntries.Add(new ModHistoryEntry
                        {
                            TimestampUtc = DateTime.UtcNow,
                            Action = "Uninstall",
                            ModName = mod.Name,
                            Category = mod.Category,
                            VersionInfo = $"v{mod.PackageVersion}",
                            Icao = mod.PrimaryAirportCode,
                            TargetPath = mod.Path
                        });

                        while (!string.IsNullOrEmpty(parent) &&
                               parent.Length > _targetDirectory.Length &&
                               Directory.Exists(parent) &&
                               Directory.GetFileSystemEntries(parent).Length == 0)
                        {
                            try { Directory.Delete(parent); } catch { break; }
                            parent = Path.GetDirectoryName(parent);
                        }
                    }
                }
                if (uninstallEntries.Count > 0)
                {
                    _organizer.HistoryLog.RecordBatch(uninstallEntries);
                }
                if (IsCommunityConfigured)
                {
                    _organizer.Linker.CleanBrokenLinks(ActiveCommunityPath);
                }
                _organizer.InstalledCache.Invalidate();
            });
            IsBusy = false;
            await LoadModsInternalAsync(forceFullRescan: false);
        }

        [RelayCommand]
        public void OpenManual(object? parameter)
        {
            var mod = ResolveTargets(parameter).FirstOrDefault(m => m.HasCompanionFiles);
            var docPath = mod?.CompanionFiles.FirstOrDefault();
            if (!string.IsNullOrEmpty(docPath) && File.Exists(docPath))
            {
                Process.Start(new ProcessStartInfo { FileName = docPath, UseShellExecute = true });
            }
        }

        [RelayCommand]
        public void OpenFolder(object? parameter)
        {
            if (parameter is string s && Directory.Exists(s))
            {
                Process.Start("explorer.exe", s);
                return;
            }

            foreach (var mod in ResolveTargets(parameter).Take(5))
            {
                if (!string.IsNullOrEmpty(mod.Path) && Directory.Exists(mod.Path))
                {
                    Process.Start("explorer.exe", mod.Path);
                }
            }
        }

        private sealed class EmptyModDatabase : IModDatabase
        {
            public Dictionary<string, Airport> Airports { get; } = new();
            public Dictionary<string, Country> Countries { get; } = new();
            public Dictionary<string, Region> Regions { get; } = new();
            public Airport? FindAirport(string code) => null;
            public string GetContinentName(string code) => code;
            public string GetCountryName(string code) => code;
            public string? GetRegionName(string code) => null;
            public Airport? GuessAirportFromCode(string code) => null;
        }
    }
}
