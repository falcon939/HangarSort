using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.IO.Abstractions;
using System.Text.Json;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace MsfsModOrganizer.Models
{
    /// <summary>
    /// ObservableCollection supporting O(N) bulk replacement with a single Reset notification
    /// so loading 1,000+ mods triggers CollectionView sorting/filtering only once.
    /// </summary>
    public class BulkObservableCollection<T> : ObservableCollection<T>
    {
        public void ReplaceAll(IEnumerable<T> items)
        {
            CheckReentrancy();
            Items.Clear();
            foreach (var item in items)
            {
                Items.Add(item);
            }
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }
    }
    public class Airport
    {
        public string Ident { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public string Continent { get; set; } = string.Empty;
        public string CountryCode { get; set; } = string.Empty;
        public string RegionCode { get; set; } = string.Empty;
        public string Municipality { get; set; } = string.Empty;
        public string Icao { get; set; } = string.Empty;
        public string Iata { get; set; } = string.Empty;
        public string Gps { get; set; } = string.Empty;
        public double? Latitude { get; set; }
        public double? Longitude { get; set; }
    }

    public class Region
    {
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Continent { get; set; } = string.Empty;
        public string IsoCountry { get; set; } = string.Empty;
        public string LocalCode { get; set; } = string.Empty;
        public string WikipediaLink { get; set; } = string.Empty;
    }

    public class Country
    {
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Continent { get; set; } = string.Empty;
    }

    public enum ConflictType
    {
        None,
        SourceDuplicateName,
        SourceIcaoCollision,
        TargetDowngrade,
        TargetIcaoCollision
    }

    public enum ConflictResolution
    {
        Unresolved,
        Skip,
        ReplaceTarget,
        InstallAnyway,
        KeepThisSkipOthers
    }

    public partial class Mod : ObservableObject
    {
        public Mod()
        {
            Warnings.CollectionChanged += (_, _) =>
            {
                OnPropertyChanged(nameof(HasWarnings));
                OnPropertyChanged(nameof(IsReady));
                OnPropertyChanged(nameof(ShowWarningIcon));
                OnPropertyChanged(nameof(ShowReadyIcon));
                OnPropertyChanged(nameof(DisplayTooltip));
                OnPropertyChanged(nameof(StatusSummary));
                OnPropertyChanged(nameof(StatusBadgeText));
            };
        }

        public Mod(string path, string name) : this()
        {
            Path = path;
            Name = name;
        }

        [ObservableProperty]
        private string _path = string.Empty;

        [ObservableProperty]
        private string _name = string.Empty;
        
        // Metadata
        [ObservableProperty]
        private string _contentType = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(DisplayTitle))]
        [NotifyPropertyChangedFor(nameof(AircraftDisplayTag))]
        [NotifyPropertyChangedFor(nameof(HasAircraftDisplayTag))]
        private string _title = string.Empty;

        public string DisplayTitle => !string.IsNullOrWhiteSpace(Title) ? Title : Name;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasCreator))]
        private string _creator = string.Empty;

        public bool HasCreator => !string.IsNullOrWhiteSpace(Creator);

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(AircraftDisplayTag))]
        [NotifyPropertyChangedFor(nameof(HasAircraftDisplayTag))]
        private string _manufacturer = string.Empty;

        [ObservableProperty]
        private string _packageVersion = "0.0.0";

        [ObservableProperty]
        private string _simVersion = "2020";

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(FormattedSize))]
        [NotifyPropertyChangedFor(nameof(HasFormattedSize))]
        private long _totalPackageSizeBytes = 0;

        public bool HasFormattedSize => TotalPackageSizeBytes > 0;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasReleaseNotes))]
        private string _releaseNotes = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasThumbnail))]
        private string _thumbnailPath = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(LibraryStatusBadge))]
        private bool _isLinked = false;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasWarnings))]
        [NotifyPropertyChangedFor(nameof(IsReady))]
        [NotifyPropertyChangedFor(nameof(ShowWarningIcon))]
        [NotifyPropertyChangedFor(nameof(ShowReadyIcon))]
        [NotifyPropertyChangedFor(nameof(StatusSummary))]
        [NotifyPropertyChangedFor(nameof(StatusBadgeText))]
        private bool _hasLayoutIssue = false;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(StatusSummary))]
        private string _layoutIssueReason = string.Empty;

        public List<string> Dependencies { get; } = new();
        public List<string> MissingDependencies { get; } = new();
        public List<string> RequiredByMods { get; } = new();
        public List<string> CompanionFiles { get; } = new();

        public bool HasCompanionFiles => CompanionFiles.Count > 0;
        public bool HasReleaseNotes => !string.IsNullOrWhiteSpace(ReleaseNotes);
        public bool HasThumbnail => !string.IsNullOrWhiteSpace(ThumbnailPath);
        public bool HasRequiredByMods => RequiredByMods.Count > 0;

        public string RequiredByCountLabel => RequiredByMods.Count > 0
            ? $"{RequiredByMods.Count}"
            : string.Empty;

        public string RequiredBySummary
        {
            get
            {
                if (RequiredByMods.Count > 0)
                {
                    var preview = string.Join(", ", RequiredByMods.Take(6));
                    var extra = RequiredByMods.Count > 6 ? $" (+{RequiredByMods.Count - 6} more)" : string.Empty;
                    return $"Declared in manifest.json by {RequiredByMods.Count} addon(s): {preview}{extra}";
                }
                return string.Empty;
            }
        }

        public void NotifyReverseDependenciesChanged()
        {
            OnPropertyChanged(nameof(HasRequiredByMods));
            OnPropertyChanged(nameof(RequiredByCountLabel));
            OnPropertyChanged(nameof(RequiredBySummary));
        }

        public string FormattedSize
        {
            get
            {
                if (TotalPackageSizeBytes <= 0) return string.Empty;
                double kb = TotalPackageSizeBytes / 1024.0;
                if (kb < 1024) return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{kb:0} KB");
                double mb = kb / 1024.0;
                if (mb < 1024) return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{mb:0.0} MB");
                double gb = mb / 1024.0;
                return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{gb:0.00} GB");
            }
        }
        
        private List<string> _airportCodes = new();
        public List<string> AirportCodes
        {
            get => _airportCodes;
            set
            {
                if (SetProperty(ref _airportCodes, value))
                {
                    OnPropertyChanged(nameof(PrimaryAirportCode));
                    OnPropertyChanged(nameof(CompactAirportCodeLabel));
                    OnPropertyChanged(nameof(HasAirportCode));
                    OnPropertyChanged(nameof(IcaoChipToolTip));
                }
            }
        }

        public bool HasAirportCode => _airportCodes != null && _airportCodes.Count > 0;

        public string PrimaryAirportCode => _airportCodes != null && _airportCodes.Count > 0
            ? string.Join(", ", _airportCodes)
            : string.Empty;

        /// <summary>
        /// Compact ICAO badge text for lists and trees (e.g. "KJFK" or "EHAM +14")
        /// so multi-airport regional packs never push the addon name off screen.
        /// </summary>
        public string CompactAirportCodeLabel
        {
            get
            {
                if (_airportCodes == null || _airportCodes.Count == 0) return string.Empty;
                if (_airportCodes.Count == 1) return _airportCodes[0];
                return $"{_airportCodes[0]} +{_airportCodes.Count - 1}";
            }
        }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasCountryCode))]
        private string _countryCode = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IcaoChipToolTip))]
        private string _countryName = string.Empty;

        public bool HasCountryCode => !string.IsNullOrWhiteSpace(CountryCode);

        public string IcaoChipToolTip
        {
            get
            {
                if (_airportCodes == null || _airportCodes.Count == 0) return string.Empty;
                if (_airportCodes.Count == 1)
                {
                    return !string.IsNullOrWhiteSpace(CountryName)
                        ? $"{_airportCodes[0]} — {CountryName}"
                        : _airportCodes[0];
                }

                var header = !string.IsNullOrWhiteSpace(CountryName)
                    ? $"{CountryName} ({_airportCodes.Count} airports)"
                    : $"{_airportCodes.Count} airports";
                var preview = string.Join(", ", _airportCodes.Take(30));
                var extra = _airportCodes.Count > 30 ? $" (+{_airportCodes.Count - 30} more)" : string.Empty;
                return $"{header}:\n{preview}{extra}";
            }
        }
        
        // Organization info
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsReady))]
        [NotifyPropertyChangedFor(nameof(ShowReadyIcon))]
        [NotifyPropertyChangedFor(nameof(DisplayCategory))]
        [NotifyPropertyChangedFor(nameof(AircraftDisplayTag))]
        [NotifyPropertyChangedFor(nameof(HasAircraftDisplayTag))]
        private string _category = "other"; // aircraft, scenery, livery, library, utility, other

        public string DisplayCategory => Category switch
        {
            "aircraft" => "Aircraft",
            "scenery" => "Scenery",
            "livery" => "Livery",
            "library" => "Library",
            "utility" => "Utility",
            _ => "Other"
        };

        /// <summary>
        /// Readable aircraft badge shown in the Addon column for aircraft packages (parallel to the ICAO badge on sceneries).
        /// </summary>
        public string AircraftDisplayTag
        {
            get
            {
                if (!string.Equals(Category, "aircraft", StringComparison.OrdinalIgnoreCase))
                    return string.Empty;

                var title = Title?.Trim() ?? string.Empty;
                var mfg = Manufacturer?.Trim() ?? string.Empty;

                if (!string.IsNullOrEmpty(title) && !string.Equals(title, Name, StringComparison.OrdinalIgnoreCase))
                {
                    // Prepend manufacturer for concise single-word model titles (e.g. "A320neo" -> "Airbus A320neo")
                    if (!string.IsNullOrEmpty(mfg) &&
                        !title.Contains(mfg, StringComparison.OrdinalIgnoreCase) &&
                        !title.Contains(' '))
                    {
                        return $"{mfg} {title}";
                    }
                    return title;
                }

                return mfg;
            }
        }

        public bool HasAircraftDisplayTag => !string.IsNullOrWhiteSpace(AircraftDisplayTag);

        public string LibraryStatusBadge
        {
            get
            {
                if (IsConflict) return "Conflict";
                if (HasWarnings) return "Warning";
                if (IgnoreIcaoConflict) return "Addon / Fix";
                if (IsLinked) return "Linked";
                return "Inactive";
            }
        }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsReady))]
        [NotifyPropertyChangedFor(nameof(DisplayTooltip))]
        [NotifyPropertyChangedFor(nameof(StatusSummary))]
        [NotifyPropertyChangedFor(nameof(StatusBadgeText))]
        [NotifyPropertyChangedFor(nameof(IsConflictResolved))]
        [NotifyPropertyChangedFor(nameof(IsUnresolvedConflict))]
        [NotifyPropertyChangedFor(nameof(CanMove))]
        [NotifyPropertyChangedFor(nameof(CanResolve))]
        [NotifyPropertyChangedFor(nameof(ResolveButtonText))]
        [NotifyPropertyChangedFor(nameof(ShowUnresolvedConflictIcon))]
        [NotifyPropertyChangedFor(nameof(ShowResolvedConflictIcon))]
        [NotifyPropertyChangedFor(nameof(ShowUpdateIcon))]
        [NotifyPropertyChangedFor(nameof(ShowWarningIcon))]
        [NotifyPropertyChangedFor(nameof(ShowReadyIcon))]
        private bool _isConflict = false;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(DisplayTooltip))]
        [NotifyPropertyChangedFor(nameof(StatusSummary))]
        private string _conflictReason = string.Empty;

        /// <summary>
        /// Connected-component group key (e.g., "EHAM / EHRD" or mod name) shared by all transitively overlapping conflicted mods
        /// so multi-ICAO conflict clusters sort adjacent to one another and can be grouped cleanly in the UI.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ConflictGroupHeader))]
        private string _conflictGroupKey = string.Empty;

        public string ConflictGroupHeader => !string.IsNullOrEmpty(ConflictGroupKey)
            ? $"Conflict Group: {ConflictGroupKey}"
            : "No Conflicts";

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsReady))]
        [NotifyPropertyChangedFor(nameof(StatusSummary))]
        [NotifyPropertyChangedFor(nameof(StatusBadgeText))]
        [NotifyPropertyChangedFor(nameof(ShowUpdateIcon))]
        [NotifyPropertyChangedFor(nameof(ShowWarningIcon))]
        [NotifyPropertyChangedFor(nameof(ShowReadyIcon))]
        private bool _isUpdate = false;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasWarnings))]
        [NotifyPropertyChangedFor(nameof(IsReady))]
        [NotifyPropertyChangedFor(nameof(StatusSummary))]
        [NotifyPropertyChangedFor(nameof(StatusBadgeText))]
        [NotifyPropertyChangedFor(nameof(ShowWarningIcon))]
        [NotifyPropertyChangedFor(nameof(ShowReadyIcon))]
        private bool _hasSameVersion = false;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(StatusSummary))]
        private string _targetVersion = string.Empty;

        [ObservableProperty]
        private bool _isManuallySelectedVersion = false;

        /// <summary>
        /// When true, this mod is marked as a scenery addon/enhancement/fix (e.g., GSX profile, taxiway fix, elevation patch)
        /// so sharing an airport ICAO with another scenery mod does not flag a conflict.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(StatusSummary))]
        [NotifyPropertyChangedFor(nameof(StatusBadgeText))]
        [NotifyPropertyChangedFor(nameof(LibraryStatusBadge))]
        private bool _ignoreIcaoConflict = false;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsReady))]
        [NotifyPropertyChangedFor(nameof(IsSkipped))]
        [NotifyPropertyChangedFor(nameof(IsConflictResolved))]
        [NotifyPropertyChangedFor(nameof(IsUnresolvedConflict))]
        [NotifyPropertyChangedFor(nameof(CanMove))]
        [NotifyPropertyChangedFor(nameof(CanResolve))]
        [NotifyPropertyChangedFor(nameof(ResolveButtonText))]
        [NotifyPropertyChangedFor(nameof(StatusSummary))]
        [NotifyPropertyChangedFor(nameof(StatusBadgeText))]
        [NotifyPropertyChangedFor(nameof(DisplayTooltip))]
        [NotifyPropertyChangedFor(nameof(ShowUnresolvedConflictIcon))]
        [NotifyPropertyChangedFor(nameof(ShowSkippedIcon))]
        [NotifyPropertyChangedFor(nameof(ShowResolvedConflictIcon))]
        [NotifyPropertyChangedFor(nameof(ShowUpdateIcon))]
        [NotifyPropertyChangedFor(nameof(ShowWarningIcon))]
        [NotifyPropertyChangedFor(nameof(ShowReadyIcon))]
        private ConflictResolution _resolution = ConflictResolution.Unresolved;

        public HashSet<ConflictType> ConflictTypes { get; } = new();
        public List<Mod> ConflictingMods { get; set; } = new();
        public List<Mod> ConflictingSourceMods { get; set; } = new();
        public List<Mod> ConflictingTargetMods { get; set; } = new();

        public bool IsSkipped => Resolution == ConflictResolution.Skip;

        public bool IsConflictResolved => IsConflict &&
            (Resolution == ConflictResolution.ReplaceTarget ||
             Resolution == ConflictResolution.InstallAnyway ||
             Resolution == ConflictResolution.KeepThisSkipOthers);

        public bool IsUnresolvedConflict => IsConflict && !IsConflictResolved && !IsSkipped;

        public bool CanMove => !string.IsNullOrEmpty(TargetPath) && !IsSkipped && (!IsConflict || IsConflictResolved);

        public bool CanResolve => IsConflict || IsSkipped;

        public string ResolveButtonText => IsUnresolvedConflict ? "RESOLVE..." : "CHANGE...";

        public bool IsReady => !IsConflict && !IsUpdate && !HasWarnings && !IsSkipped;

        // Mutually exclusive UI status icon visibility flags
        public bool ShowUnresolvedConflictIcon => IsUnresolvedConflict;
        public bool ShowSkippedIcon => IsSkipped;
        public bool ShowResolvedConflictIcon => IsConflictResolved;
        public bool ShowUpdateIcon => !IsConflict && !IsSkipped && IsUpdate;
        public bool ShowWarningIcon => !IsConflict && !IsSkipped && !IsUpdate && HasWarnings;
        public bool ShowReadyIcon => IsReady;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanMove))]
        private string _targetPath = string.Empty;

        /// <summary>
        /// Path where the currently installed version of this mod lives in the target directory.
        /// Set by ConflictDetector when an update, same-version, or downgrade match is found.
        /// Used by ExecuteMove to remove the old version before installing the new one.
        /// </summary>
        [ObservableProperty]
        private string _existingInstalledPath = string.Empty;

        /// <summary>
        /// All paths in the target directory where an existing copy of this mod was found,
        /// ensuring every old copy is removed completely before installing an update.
        /// </summary>
        public List<string> ExistingInstalledPaths { get; } = new();

        public ObservableCollection<string> Warnings { get; } = new();

        public bool HasWarnings => Warnings.Count > 0 || HasSameVersion || HasLayoutIssue;

        public string StatusBadgeText
        {
            get
            {
                if (IsSkipped) return "SKIPPED";
                if (IsConflictResolved) return "RESOLVED";
                if (IsConflict) return "CONFLICT";
                if (IsUpdate) return "UPDATE";
                if (HasWarnings) return "WARNING";
                return "READY";
            }
        }

        public string StatusSummary
        {
            get
            {
                if (IsSkipped)
                {
                    return !string.IsNullOrEmpty(ConflictReason)
                        ? $"Skipped — {ConflictReason}"
                        : "Skipped by user";
                }
                if (IsConflictResolved)
                {
                    var actionLabel = Resolution switch
                    {
                        ConflictResolution.ReplaceTarget => "Replace Target",
                        ConflictResolution.InstallAnyway => "Install Anyway (Keep Both)",
                        ConflictResolution.KeepThisSkipOthers => "Keep This & Skip Others",
                        _ => "Resolved"
                    };
                    return !string.IsNullOrEmpty(ConflictReason)
                        ? $"[{actionLabel}] {ConflictReason}"
                        : actionLabel;
                }
                if (IsConflict) return ConflictReason;
                if (IsUpdate) return !string.IsNullOrEmpty(ConflictReason) ? ConflictReason : $"Update: v{TargetVersion} -> v{PackageVersion}";
                if (Warnings.Count > 0) return string.Join(" | ", Warnings);
                if (HasSameVersion) return ConflictReason;
                if (IgnoreIcaoConflict) return "Ready (Scenery Addon / Fix — ICAO overlap ignored)";
                return "Ready";
            }
        }

        public string DisplayTooltip 
        {
            get
            {
                if (!string.IsNullOrEmpty(ConflictReason)) return ConflictReason;
                if (Warnings.Count > 0) return string.Join("\n", Warnings);
                return string.Empty;
            }
        }

        public Version VersionTuple 
        {
            get 
            {
                if (Version.TryParse(PackageVersion, out var ver))
                    return ver;
                return new Version(0, 0, 0);
            }
        }

        public bool LoadMetadata(IFileSystem? fileSystem = null)
        {
            var fs = fileSystem ?? new FileSystem();
            var manifestPath = fs.Path.Combine(Path, "manifest.json");
            if (!fs.File.Exists(manifestPath))
                return false;
                
            try
            {
                var jsonString = fs.File.ReadAllText(manifestPath);
                using JsonDocument doc = JsonDocument.Parse(jsonString);
                var root = doc.RootElement;
                
                if (root.TryGetProperty("content_type", out var ct))
                    ContentType = ct.GetString()?.ToUpper() ?? "";
                    
                if (root.TryGetProperty("title", out var title))
                    Title = title.GetString() ?? "";
                    
                if (root.TryGetProperty("creator", out var creator))
                    Creator = creator.GetString() ?? "";
                    
                if (root.TryGetProperty("manufacturer", out var mfg))
                    Manufacturer = mfg.GetString() ?? "";
                    
                if (root.TryGetProperty("package_version", out var pv))
                    PackageVersion = pv.GetString() ?? "0.0.0";

                // Detect MSFS 2024 vs MSFS 2020 compatibility
                bool is2024 = false;
                if (root.TryGetProperty("builder", out var builderProp))
                {
                    var builderStr = builderProp.GetString() ?? "";
                    if (builderStr.Contains("2024", StringComparison.OrdinalIgnoreCase))
                        is2024 = true;
                }
                if (!is2024 && root.TryGetProperty("minimum_compatibility_version", out var minCompat))
                {
                    var compatStr = minCompat.GetString() ?? "";
                    if (!string.IsNullOrWhiteSpace(compatStr) && Version.TryParse(compatStr, out var compatVer) && compatVer.Major >= 2)
                        is2024 = true;
                }
                if (!is2024)
                {
                    var airplanesDir = fs.Path.Combine(Path, "SimObjects", "Airplanes");
                    if (fs.Directory.Exists(airplanesDir))
                    {
                        foreach (var acDir in fs.Directory.GetDirectories(airplanesDir))
                        {
                            if (fs.Directory.Exists(fs.Path.Combine(acDir, "common")) ||
                                fs.Directory.Exists(fs.Path.Combine(acDir, "presets")) ||
                                fs.Directory.Exists(fs.Path.Combine(acDir, "attachments")))
                            {
                                is2024 = true;
                                break;
                            }
                        }
                    }
                }
                SimVersion = is2024 ? "2024" : "2020";

                // Parse package size if present
                if (root.TryGetProperty("total_package_size", out var sizeProp))
                {
                    if (sizeProp.ValueKind == JsonValueKind.String && long.TryParse(sizeProp.GetString(), out long parsedSize))
                        TotalPackageSizeBytes = parsedSize;
                    else if (sizeProp.ValueKind == JsonValueKind.Number && sizeProp.TryGetInt64(out long numSize))
                        TotalPackageSizeBytes = numSize;
                }

                // Parse dependencies
                Dependencies.Clear();
                if (root.TryGetProperty("dependencies", out var deps) && deps.ValueKind == JsonValueKind.Array)
                {
                    foreach (var dep in deps.EnumerateArray())
                    {
                        if (dep.TryGetProperty("name", out var depNameProp))
                        {
                            var depName = depNameProp.GetString();
                            if (!string.IsNullOrWhiteSpace(depName) && !Dependencies.Contains(depName, StringComparer.OrdinalIgnoreCase))
                            {
                                Dependencies.Add(depName);
                            }
                        }
                    }
                }

                // Parse release notes
                if (root.TryGetProperty("release_notes", out var rn) && rn.ValueKind == JsonValueKind.Object)
                {
                    if (rn.TryGetProperty("neutral", out var neutral) && neutral.ValueKind == JsonValueKind.Object)
                    {
                        var parts = new List<string>();
                        if (neutral.TryGetProperty("LastUpdate", out var lastUpd) && !string.IsNullOrWhiteSpace(lastUpd.GetString()))
                            parts.Add(lastUpd.GetString()!.Replace("\\n", "\n"));
                        if (neutral.TryGetProperty("OlderHistory", out var older) && !string.IsNullOrWhiteSpace(older.GetString()))
                            parts.Add(older.GetString()!.Replace("\\n", "\n"));
                        ReleaseNotes = string.Join("\n\n", parts).Trim();
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error reading manifest for {Name}: {ex.Message}");
                return false;
            }

            // Read ContentInfo for airport codes & Thumbnail.jpg
            var contentInfoDir = fs.Path.Combine(Path, "ContentInfo");
            if (fs.Directory.Exists(contentInfoDir))
            {
                var historyFiles = fs.Directory.GetFiles(contentInfoDir, "ContentHistory.json", SearchOption.AllDirectories);
                foreach (var hf in historyFiles)
                {
                    try
                    {
                        var jsonString = fs.File.ReadAllText(hf);
                        using JsonDocument doc = JsonDocument.Parse(jsonString);
                        var root = doc.RootElement;
                        if (root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var item in items.EnumerateArray())
                            {
                                if (item.TryGetProperty("type", out var type) && type.GetString() == "Airport")
                                {
                                    if (item.TryGetProperty("content", out var content))
                                    {
                                        var code = content.GetString();
                                        if (!string.IsNullOrEmpty(code) && !AirportCodes.Contains(code))
                                        {
                                            AirportCodes.Add(code);
                                        }
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                }
            }

            EnsureThumbnailResolved(fs);

            // Discover bundled companion manuals/docs inside the package folder
            DiscoverLocalCompanionFiles(fs);

            return true;
        }

        private bool _thumbnailProbed;

        public void EnsureThumbnailResolved(IFileSystem? fileSystem = null)
        {
            if (!string.IsNullOrWhiteSpace(ThumbnailPath) || _thumbnailProbed) return;
            _thumbnailProbed = true;

            var fs = fileSystem ?? new FileSystem();
            if (string.IsNullOrWhiteSpace(Path) || !fs.Directory.Exists(Path)) return;

            static bool IsImageExt(IFileSystem f, string file)
            {
                var ext = f.Path.GetExtension(file);
                return ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
                       ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                       ext.Equals(".png", StringComparison.OrdinalIgnoreCase);
            }

            try
            {
                // 1. ContentInfo/Thumbnail.* or preview image (scenery & marketplace packages)
                var contentInfoDir = fs.Path.Combine(Path, "ContentInfo");
                if (fs.Directory.Exists(contentInfoDir))
                {
                    var thumbs = fs.Directory.GetFiles(contentInfoDir, "Thumbnail.*", SearchOption.AllDirectories)
                        .Where(f => IsImageExt(fs, f))
                        .ToArray();
                    if (thumbs.Length > 0)
                    {
                        ThumbnailPath = thumbs[0];
                        return;
                    }

                    var anyImg = fs.Directory.GetFiles(contentInfoDir, "*.*", SearchOption.AllDirectories)
                        .FirstOrDefault(f => IsImageExt(fs, f));
                    if (anyImg != null)
                    {
                        ThumbnailPath = anyImg;
                        return;
                    }
                }

                // 2. SimObjects/Airplanes/* shallow thumbnail folders (MSFS 2020 texture* & MSFS 2024 common/presets)
                var airplanesDir = fs.Path.Combine(Path, "SimObjects", "Airplanes");
                if (fs.Directory.Exists(airplanesDir))
                {
                    foreach (var acDir in fs.Directory.GetDirectories(airplanesDir))
                    {
                        var commonThumbDir = fs.Path.Combine(acDir, "common", "thumbnail");
                        if (fs.Directory.Exists(commonThumbDir))
                        {
                            var found = PickBestThumbnailFile(fs, commonThumbDir);
                            if (found != null) { ThumbnailPath = found; return; }
                        }

                        var presetsDir = fs.Path.Combine(acDir, "presets");
                        if (fs.Directory.Exists(presetsDir))
                        {
                            foreach (var preset in fs.Directory.GetDirectories(presetsDir))
                            {
                                var presetThumbDir = fs.Path.Combine(preset, "thumbnail");
                                if (fs.Directory.Exists(presetThumbDir))
                                {
                                    var found = PickBestThumbnailFile(fs, presetThumbDir);
                                    if (found != null) { ThumbnailPath = found; return; }
                                }
                            }
                        }

                        foreach (var subDir in fs.Directory.GetDirectories(acDir, "texture*"))
                        {
                            var found = PickBestThumbnailFile(fs, subDir);
                            if (found != null) { ThumbnailPath = found; return; }
                        }
                    }
                }

                // 3. Top-level package thumbnail.*
                var rootThumb = PickBestThumbnailFile(fs, Path);
                if (rootThumb != null)
                {
                    ThumbnailPath = rootThumb;
                }
            }
            catch { }
        }

        private static string? PickBestThumbnailFile(IFileSystem fs, string directory)
        {
            var candidates = fs.Directory.GetFiles(directory, "thumbnail*.*", SearchOption.TopDirectoryOnly)
                .Where(f =>
                {
                    var ext = fs.Path.GetExtension(f);
                    return ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
                           ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                           ext.Equals(".png", StringComparison.OrdinalIgnoreCase);
                })
                .OrderBy(f => fs.Path.GetFileNameWithoutExtension(f).Contains("small", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ThenBy(f => f.Length)
                .ToList();

            return candidates.FirstOrDefault();
        }

        public void DiscoverLocalCompanionFiles(IFileSystem? fileSystem = null)
        {
            var fs = fileSystem ?? new FileSystem();
            if (string.IsNullOrEmpty(Path) || !fs.Directory.Exists(Path)) return;

            try
            {
                var docExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".pdf", ".md", ".txt" };
                foreach (var file in fs.Directory.GetFiles(Path, "*", SearchOption.TopDirectoryOnly))
                {
                    var ext = fs.Path.GetExtension(file);
                    if (docExts.Contains(ext) && !CompanionFiles.Contains(file, StringComparer.OrdinalIgnoreCase))
                    {
                        CompanionFiles.Add(file);
                    }
                }

                var docsSubDir = fs.Path.Combine(Path, "_Documentation");
                if (fs.Directory.Exists(docsSubDir))
                {
                    foreach (var file in fs.Directory.GetFiles(docsSubDir, "*", SearchOption.AllDirectories))
                    {
                        if (!CompanionFiles.Contains(file, StringComparer.OrdinalIgnoreCase))
                        {
                            CompanionFiles.Add(file);
                        }
                    }
                }

                // Sort companion files so .pdf manuals always take priority over .md/.txt files
                CompanionFiles.Sort((a, b) =>
                {
                    int Rank(string p)
                    {
                        var ext = fs.Path.GetExtension(p);
                        if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase)) return 0;
                        if (ext.Equals(".md", StringComparison.OrdinalIgnoreCase)) return 1;
                        return 2;
                    }
                    return Rank(a).CompareTo(Rank(b));
                });

                OnPropertyChanged(nameof(HasCompanionFiles));
            }
            catch { }
        }
    }
}
