using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Threading;
using Microsoft.VisualBasic.FileIO;
using MsfsModOrganizer.Models;
using SearchOption = System.IO.SearchOption;

namespace MsfsModOrganizer.Services
{
    public record OperationProgress(string Stage, string Detail, int Current, int Total, int Percent, bool IsIndeterminate = false);

    public record MoveRecord(string ModName, string OriginalSourcePath, string MovedTargetPath);

    public class ModOrganizer
    {
        private static readonly string[] BuiltInDependencyPrefixes =
        {
            "fs-base", "asobo-", "microsoft-", "workingtitle-"
        };

        private readonly IModDatabase _database;
        private readonly IFileSystem _fileSystem;
        private readonly ModCategorizer _categorizer;
        private readonly ConflictDetector _detector;
        private readonly ModScanner _scanner;
        private readonly OverrideManager _overrides;
        private readonly ArchiveExtractor _extractor;
        private readonly InstalledModsCache _installedCache;
        private readonly ModHistoryLog _historyLog;
        private readonly CommunityLinker _linker;
        private readonly AppSettings? _settings;
        private readonly List<MoveRecord> _lastMoveBatch = new();

        public OverrideManager Overrides => _overrides;
        public IModDatabase Database => _database;
        public InstalledModsCache InstalledCache => _installedCache;
        public ModHistoryLog HistoryLog => _historyLog;
        public CommunityLinker Linker => _linker;
        public IReadOnlyList<MoveRecord> LastMoveBatch => _lastMoveBatch;
        public bool CanUndoLastMove => _lastMoveBatch.Count > 0;

        public ModOrganizer(IModDatabase database, IFileSystem? fileSystem = null, AppSettings? settings = null, Action? saveSettingsCallback = null)
        {
            _database = database;
            _fileSystem = fileSystem ?? new System.IO.Abstractions.FileSystem();
            _settings = settings;
            _categorizer = new ModCategorizer(_database, _fileSystem);
            _detector = new ConflictDetector(_database);
            _scanner = new ModScanner(_fileSystem);
            _overrides = new OverrideManager(fileSystem: _fileSystem);
            _extractor = new ArchiveExtractor(_fileSystem, settings, saveSettingsCallback);
            _installedCache = new InstalledModsCache(_fileSystem);
            _historyLog = new ModHistoryLog(_fileSystem);
            _linker = new CommunityLinker(_fileSystem);
        }

        /// <summary>
        /// Builds the reverse dependency map across installed mods ("Who uses this library?")
        /// and flags any missing third-party dependencies.
        /// </summary>
        public static void PopulateReverseDependencies(IReadOnlyList<Mod> mods)
        {
            var byName = new Dictionary<string, List<Mod>>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in mods)
            {
                m.RequiredByMods.Clear();
                if (string.IsNullOrWhiteSpace(m.Name)) continue;
                if (!byName.TryGetValue(m.Name, out var list))
                {
                    list = new List<Mod>();
                    byName[m.Name] = list;
                }
                list.Add(m);
            }

            foreach (var consumer in mods)
            {
                if (consumer.Dependencies.Count == 0) continue;
                foreach (var depName in consumer.Dependencies)
                {
                    if (string.IsNullOrWhiteSpace(depName)) continue;
                    if (byName.TryGetValue(depName, out var providers))
                    {
                        foreach (var provider in providers)
                        {
                            if (!ReferenceEquals(provider, consumer) &&
                                !provider.RequiredByMods.Contains(consumer.Name, StringComparer.OrdinalIgnoreCase))
                            {
                                provider.RequiredByMods.Add(consumer.Name);
                            }
                        }
                    }
                }
            }

            foreach (var m in mods)
            {
                if (m.RequiredByMods.Count > 1)
                {
                    m.RequiredByMods.Sort(StringComparer.OrdinalIgnoreCase);
                }
                m.NotifyReverseDependenciesChanged();
            }
        }

        public (List<Mod> Mods, List<string> ArchivesFound) PreScanSource(string sourcePath)
        {
            return _scanner.FindMods(sourcePath);
        }

        public List<Mod> ScanAndAnalyze(
            string sourcePath,
            string targetBasePath,
            Action<int, int, string>? progress = null,
            bool extractArchives = true,
            Func<string, string?>? passwordProvider = null,
            (List<Mod> Mods, List<string> ArchivesFound)? preScanned = null,
            Action<OperationProgress>? richProgress = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Invoke(0, 100, "Scanning directories...");
            richProgress?.Invoke(new OperationProgress("Scanning Source Folder", "Looking for mod packages and archives...", 0, 100, 0, true));

            var (mods, archives) = preScanned ?? _scanner.FindMods(sourcePath);
            int totalArchives = extractArchives ? archives.Count : 0;

            if (extractArchives && archives.Count > 0)
            {
                bool shouldDeleteArchives = _settings?.DeleteArchivesAfterExtraction ?? true;
                string extractionRoot = GetOptimalExtractionRoot(sourcePath, targetBasePath);

                for (int a = 0; a < archives.Count; a++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var archive = archives[a];
                    var archiveName = _fileSystem.Path.GetFileName(archive);

                    progress?.Invoke(a + 1, totalArchives + mods.Count, $"Extracting {archiveName}...");
                    richProgress?.Invoke(new OperationProgress(
                        "Extracting Addon Archives",
                        $"{archiveName} (Archive {a + 1} of {archives.Count})",
                        a,
                        archives.Count,
                        (int)Math.Round(a * 100.0 / archives.Count)));

                    int archiveIdx = a;
                    var sandboxPath = _extractor.ExtractToSandbox(
                        archive,
                        extractionRoot,
                        logMsg => progress?.Invoke(archiveIdx + 1, totalArchives, $"[Archive] {logMsg}"),
                        count => progress?.Invoke(archiveIdx + 1, totalArchives, $"Extracting {archiveName} ({count} files)..."),
                        passwordProvider: passwordProvider,
                        percentCallback: pct =>
                        {
                            int overallPct = (int)Math.Round(((archiveIdx * 100.0) + pct) / archives.Count);
                            richProgress?.Invoke(new OperationProgress(
                                "Extracting Addon Archives",
                                $"{archiveName} (Archive {archiveIdx + 1} of {archives.Count}) — {pct}%",
                                archiveIdx + 1,
                                archives.Count,
                                Math.Clamp(overallPct, 0, 100)));
                        },
                        cancellationToken: cancellationToken);

                    if (sandboxPath != null)
                    {
                        var (extractedMods, _) = _scanner.FindMods(sandboxPath);
                        if (extractedMods.Count > 0)
                        {
                            mods.AddRange(extractedMods);

                            if (shouldDeleteArchives)
                            {
                                foreach (var volume in ArchiveExtractor.GetRelatedArchiveVolumes(archive, _fileSystem))
                                {
                                    DeleteFileSafe(volume);
                                }
                            }
                        }
                        else
                        {
                            progress?.Invoke(a + 1, totalArchives, $"Skipping {archiveName} (no MSFS manifest.json found inside)");
                            try { DeleteDirectorySafe(sandboxPath, allowRecycleBin: false); } catch { }
                        }
                    }
                }
            }

            int totalMods = Math.Max(1, mods.Count);
            for (int i = 0; i < mods.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var mod = mods[i];
                progress?.Invoke(i + 1, mods.Count, mod.Name);

                if (i % 5 == 0 || i == mods.Count - 1)
                {
                    int pct = (int)Math.Round((i + 1) * 100.0 / totalMods);
                    richProgress?.Invoke(new OperationProgress(
                        "Analyzing & Categorizing Mods",
                        $"{mod.Name} ({i + 1} of {mods.Count})",
                        i + 1,
                        mods.Count,
                        pct));
                }

                AnalyzeSingleMod(mod, sourcePath, targetBasePath);
            }

            richProgress?.Invoke(new OperationProgress(
                "Checking Conflicts & Dependencies",
                "Comparing against installed mods in target folder...",
                mods.Count,
                mods.Count,
                95,
                true));

            var existingMods = _installedCache.GetInstalledMods(targetBasePath, _database, _overrides, maxDepth: 6);
            _detector.DetectConflicts(mods, existingMods);
            CheckDependencies(mods, existingMods);

            richProgress?.Invoke(new OperationProgress("Scan Complete", $"Found {mods.Count} mod(s).", mods.Count, mods.Count, 100));
            return mods;
        }

        public void ReAnalyzeMods(IList<Mod> modsToRefresh, IList<Mod> allMods, string targetBasePath, string? sourcePath = null)
        {
            foreach (var mod in modsToRefresh)
            {
                mod.Warnings.Clear();
                mod.AirportCodes.Clear();
                mod.CompanionFiles.Clear();
                mod.LoadMetadata(_fileSystem);
                AnalyzeSingleMod(mod, sourcePath ?? string.Empty, targetBasePath);
            }

            var existingMods = _installedCache.GetInstalledMods(targetBasePath, _database, _overrides, maxDepth: 6);
            _detector.DetectConflicts(allMods.ToList(), existingMods);
            CheckDependencies(allMods, existingMods);
        }

        public void ReCheckConflicts(IList<Mod> currentMods, string targetBasePath)
        {
            var existingMods = _installedCache.GetInstalledMods(targetBasePath, _database, _overrides, maxDepth: 6);
            _detector.DetectConflicts(currentMods.ToList(), existingMods);
            CheckDependencies(currentMods, existingMods);
        }

        public void SetIgnoreIcaoConflict(IEnumerable<Mod> mods, bool ignore)
        {
            foreach (var mod in mods)
            {
                _overrides.SetOverride(mod.Name, "ignore_icao_conflict", ignore ? "true" : null, autoSave: false);
                mod.IgnoreIcaoConflict = ignore;
            }
            _overrides.Save();
        }

        public int RebuildModLayout(Mod mod)
        {
            int count = LayoutGenerator.RegenerateLayout(mod.Path, _fileSystem);
            var (isValid, reason) = LayoutGenerator.ValidateLayout(mod.Path, _fileSystem);
            mod.HasLayoutIssue = !isValid;
            mod.LayoutIssueReason = reason;
            var layoutWarnings = mod.Warnings.Where(w => w.StartsWith("Layout issue:", StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var lw in layoutWarnings) mod.Warnings.Remove(lw);
            _installedCache.Invalidate();
            return count;
        }

        /// <summary>
        /// Computes which already-installed scenery packages in targetBasePath would move under the current
        /// SceneryRegionMode / SceneryRegionCountries settings (skipping collisions where destination already exists).
        /// </summary>
        public List<(Mod Mod, string NewTargetPath)> PlanInstalledSceneryReorganization(string targetBasePath)
        {
            var plan = new List<(Mod Mod, string NewTargetPath)>();
            if (string.IsNullOrWhiteSpace(targetBasePath) || !_fileSystem.Directory.Exists(targetBasePath))
                return plan;

            var installed = _installedCache.GetInstalledMods(targetBasePath, _database, _overrides, maxDepth: 6);
            var plannedDestinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var mod in installed.Where(m => string.Equals(m.Category, "scenery", StringComparison.OrdinalIgnoreCase)))
            {
                if (string.IsNullOrWhiteSpace(mod.Path) || !_fileSystem.Directory.Exists(mod.Path))
                    continue;

                Airport? location = null;
                if (mod.AirportCodes.Count > 0)
                {
                    location = _database.FindAirport(mod.AirportCodes[0]) ?? _database.GuessAirportFromCode(mod.AirportCodes[0]);
                }
                if (location == null)
                {
                    var (_, guessedLoc) = _categorizer.Categorize(mod);
                    location = guessedLoc;
                }

                string newTarget = GetTargetPath(targetBasePath, mod, location);
                if (string.IsNullOrWhiteSpace(newTarget) || PathsEqual(mod.Path, newTarget))
                    continue;

                string normDest = _fileSystem.Path.GetFullPath(newTarget).TrimEnd('\\', '/');
                if (_fileSystem.Directory.Exists(newTarget) || !plannedDestinations.Add(normDest))
                    continue;

                plan.Add((mod, newTarget));
            }

            return plan;
        }

        /// <summary>
        /// Relocates installed scenery packages to match updated Country/State folder rules,
        /// cleans empty legacy folders, and automatically updates active MSFS Community junctions.
        /// </summary>
        public (int Moved, int Relinked) ReorganizeInstalledSceneries(
            string targetBasePath,
            IReadOnlyList<(Mod Mod, string NewTargetPath)> plan,
            Action<string>? logCallback = null,
            Action<OperationProgress>? richProgress = null,
            CancellationToken cancellationToken = default)
        {
            if (plan.Count == 0) return (0, 0);

            string? communityPath = _settings?.CommunityPath;
            bool manageLinks = !string.IsNullOrWhiteSpace(communityPath) &&
                               !PathsEqual(communityPath, targetBasePath);

            if (manageLinks)
            {
                _linker.RefreshLinkStates(plan.Select(p => p.Mod), communityPath);
            }

            int moved = 0;
            int relinked = 0;
            int total = plan.Count;

            for (int i = 0; i < total; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (mod, newTargetPath) = plan[i];

                richProgress?.Invoke(new OperationProgress(
                    "Reorganizing Scenery Folders",
                    $"{mod.Name} ({i + 1} of {total})",
                    i + 1,
                    total,
                    (int)Math.Round((i + 1) * 100.0 / total)));

                try
                {
                    if (!_fileSystem.Directory.Exists(mod.Path) || _fileSystem.Directory.Exists(newTargetPath))
                        continue;

                    bool wasLinked = manageLinks && mod.IsLinked;
                    string oldPath = mod.Path;

                    if (wasLinked)
                    {
                        _linker.UnlinkMod(mod, communityPath);
                    }

                    var newParent = _fileSystem.Path.GetDirectoryName(newTargetPath);
                    if (!string.IsNullOrEmpty(newParent))
                    {
                        _fileSystem.Directory.CreateDirectory(newParent);
                    }

                    MoveDirectorySafe(oldPath, newTargetPath);
                    mod.Path = newTargetPath;
                    moved++;

                    if (wasLinked)
                    {
                        if (_linker.LinkMod(mod, communityPath).Success)
                        {
                            relinked++;
                        }
                    }

                    CleanupEmptyParentDirectories(oldPath, targetBasePath, logCallback, mod.Name);
                    logCallback?.Invoke($"Reorganized '{mod.Name}' -> {newTargetPath}");
                }
                catch (Exception ex)
                {
                    logCallback?.Invoke($"Could not reorganize '{mod.Name}': {ex.Message}");
                }
            }

            if (moved > 0)
            {
                _installedCache.Invalidate();
                if (manageLinks)
                {
                    _linker.CleanBrokenLinks(communityPath);
                }
            }

            return (moved, relinked);
        }

        private void AnalyzeSingleMod(Mod mod, string sourcePath, string targetBasePath)
        {
            var validCodes = new List<string>();
            foreach (var code in mod.AirportCodes)
            {
                if (_database.FindAirport(code) != null)
                    validCodes.Add(code);
            }
            mod.AirportCodes = validCodes;

            var overrideMan = _overrides.GetOverride(mod.Name, "manufacturer");
            if (overrideMan != null) mod.Manufacturer = overrideMan;

            var overrideIcao = _overrides.GetOverride(mod.Name, "icao");
            if (overrideIcao != null)
            {
                var overriddenCodes = new List<string>();
                if (overrideIcao != "")
                {
                    overriddenCodes.Add(overrideIcao);
                }
                mod.AirportCodes = overriddenCodes;
            }

            var (category, location) = _categorizer.Categorize(mod);

            if (overrideIcao != null)
            {
                if (overrideIcao == "")
                {
                    location = null;
                }
                else
                {
                    var overriddenLocation = _database.FindAirport(overrideIcao) ?? _database.GuessAirportFromCode(overrideIcao);
                    if (overriddenLocation != null)
                    {
                        location = overriddenLocation;
                        category = "scenery";
                    }
                }
            }

            if (location != null && !string.IsNullOrWhiteSpace(location.CountryCode))
            {
                mod.CountryCode = location.CountryCode.ToUpperInvariant();
                mod.CountryName = _database.GetCountryName(location.CountryCode);
            }
            else
            {
                mod.CountryCode = string.Empty;
                mod.CountryName = string.Empty;
            }

            var overrideCat = _overrides.GetOverride(mod.Name, "category");
            if (!string.IsNullOrEmpty(overrideCat))
            {
                category = overrideCat.ToLowerInvariant();
            }

            mod.Category = category ?? "other";
            mod.IgnoreIcaoConflict = string.Equals(_overrides.GetOverride(mod.Name, "ignore_icao_conflict"), "true", StringComparison.OrdinalIgnoreCase);

            if (overrideIcao == null && location != null && location.Ident != "CITY" && !string.IsNullOrEmpty(location.Ident))
            {
                var displayCode = !string.IsNullOrEmpty(location.Icao) ? location.Icao : location.Ident;
                if (!mod.AirportCodes.Contains(displayCode))
                {
                    var updatedCodes = new List<string>(mod.AirportCodes) { displayCode };
                    mod.AirportCodes = updatedCodes;
                }
            }

            if (mod.Category == "scenery" && location == null)
            {
                mod.Warnings.Add("Missing location data. Will be moved to Unsorted.");
            }

            // Validate layout.json health
            var (layoutValid, layoutReason) = LayoutGenerator.ValidateLayout(mod.Path, _fileSystem);
            mod.HasLayoutIssue = !layoutValid;
            mod.LayoutIssueReason = layoutReason;
            if (!layoutValid)
            {
                var msg = $"Layout issue: {layoutReason}";
                if (!mod.Warnings.Contains(msg))
                {
                    mod.Warnings.Add(msg);
                }
            }

            // Discover companion files (manual.pdf, README.txt, etc.) in dedicated wrapper folder
            if (!string.IsNullOrEmpty(sourcePath))
            {
                DiscoverWrapperCompanionFiles(mod, sourcePath);
            }

            mod.TargetPath = GetTargetPath(targetBasePath, mod, location);
        }

        private void CheckDependencies(IList<Mod> incomingMods, IList<Mod> existingMods)
        {
            var availableNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var existing in existingMods) availableNames.Add(existing.Name);
            foreach (var incoming in incomingMods)
            {
                if (!incoming.IsSkipped) availableNames.Add(incoming.Name);
            }

            foreach (var mod in incomingMods)
            {
                var oldDepWarnings = mod.Warnings.Where(w => w.StartsWith("Missing dependency:", StringComparison.OrdinalIgnoreCase)).ToList();
                foreach (var dw in oldDepWarnings) mod.Warnings.Remove(dw);
                mod.MissingDependencies.Clear();

                foreach (var dep in mod.Dependencies)
                {
                    if (BuiltInDependencyPrefixes.Any(prefix => dep.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    if (!availableNames.Contains(dep))
                    {
                        mod.MissingDependencies.Add(dep);
                        mod.Warnings.Add($"Missing dependency: '{dep}' is not installed.");
                    }
                }
            }
        }

        private void DiscoverWrapperCompanionFiles(Mod mod, string sourcePath)
        {
            var wrapperDir = GetDedicatedWrapperDirectory(mod.Path, sourcePath);
            if (string.IsNullOrEmpty(wrapperDir) || !_fileSystem.Directory.Exists(wrapperDir)) return;

            try
            {
                foreach (var entry in GetWrapperCompanionEntries(wrapperDir, mod.Path))
                {
                    if (_fileSystem.File.Exists(entry))
                    {
                        if (!mod.CompanionFiles.Contains(entry, StringComparer.OrdinalIgnoreCase))
                        {
                            mod.CompanionFiles.Add(entry);
                        }
                    }
                    else if (_fileSystem.Directory.Exists(entry))
                    {
                        foreach (var subFile in _fileSystem.Directory.GetFiles(entry, "*", SearchOption.AllDirectories))
                        {
                            if (!mod.CompanionFiles.Contains(subFile, StringComparer.OrdinalIgnoreCase))
                            {
                                mod.CompanionFiles.Add(subFile);
                            }
                        }
                    }
                }
            }
            catch { }
        }

        private string? GetDedicatedWrapperDirectory(string modPath, string sourcePath)
        {
            if (string.IsNullOrEmpty(modPath) || string.IsNullOrEmpty(sourcePath)) return null;
            var parentDir = _fileSystem.Path.GetDirectoryName(modPath);
            if (string.IsNullOrEmpty(parentDir)) return null;

            var stagingDir = GetStagingPath(sourcePath);
            if (IsSubPathOf(parentDir, sourcePath) && !IsSamePath(parentDir, stagingDir))
            {
                if (!_fileSystem.File.Exists(_fileSystem.Path.Combine(parentDir, "manifest.json")))
                {
                    return parentDir;
                }
            }
            return null;
        }

        private List<string> GetWrapperCompanionEntries(string wrapperDir, string currentModPath)
        {
            var companions = new List<string>();
            if (!_fileSystem.Directory.Exists(wrapperDir)) return companions;

            foreach (var file in _fileSystem.Directory.GetFiles(wrapperDir))
            {
                if (!ArchiveExtractor.IsArchive(file))
                {
                    companions.Add(file);
                }
            }

            foreach (var subDir in _fileSystem.Directory.GetDirectories(wrapperDir))
            {
                if (IsSamePath(subDir, currentModPath)) continue;
                if (ContainsAnyModManifest(subDir)) continue;
                companions.Add(subDir);
            }

            return companions;
        }

        private bool ContainsAnyModManifest(string directoryPath)
        {
            try
            {
                if (_fileSystem.File.Exists(_fileSystem.Path.Combine(directoryPath, "manifest.json")))
                    return true;

                return _fileSystem.Directory.GetFiles(directoryPath, "manifest.json", SearchOption.AllDirectories).Length > 0;
            }
            catch
            {
                return false;
            }
        }

        public string GetTargetPath(string basePath, Mod mod, Airport? location)
        {
            var category = mod.Category;

            var manualCont = _overrides.GetOverride(mod.Name, "manual_continent");
            var manualCountry = _overrides.GetOverride(mod.Name, "manual_country");
            var manualRegion = _overrides.GetOverride(mod.Name, "manual_region");

            if (category == "scenery" && (!string.IsNullOrEmpty(manualCont) || !string.IsNullOrEmpty(manualCountry)))
            {
                var cont = !string.IsNullOrEmpty(manualCont) ? manualCont : "Unknown";
                var country = !string.IsNullOrEmpty(manualCountry) ? manualCountry : "Unknown";
                return !string.IsNullOrEmpty(manualRegion) 
                    ? _fileSystem.Path.Combine(basePath, "Scenery", cont, country, manualRegion, mod.Name)
                    : _fileSystem.Path.Combine(basePath, "Scenery", cont, country, mod.Name);
            }

            if (category == "library") return _fileSystem.Path.Combine(basePath, "Scenery", "Libraries", mod.Name);

            if (category == "scenery" && location != null)
            {
                if (location.Type == "City Pack")
                {
                    var country = _database.GetCountryName(location.CountryCode);
                    var continent = _database.Countries.TryGetValue(location.CountryCode, out var c) ? _database.GetContinentName(c.Continent) : "Unknown";
                    return _fileSystem.Path.Combine(basePath, "Scenery", continent, country, mod.Name);
                }

                var contName = _database.GetContinentName(location.Continent);
                var cName = _database.GetCountryName(location.CountryCode);
                bool useRegion = _settings?.ShouldUseRegionSubfolder(location.CountryCode, cName) ?? true;
                var rName = useRegion ? _database.GetRegionName(location.RegionCode) : null;

                return !string.IsNullOrEmpty(rName)
                    ? _fileSystem.Path.Combine(basePath, "Scenery", contName, cName, rName, mod.Name)
                    : _fileSystem.Path.Combine(basePath, "Scenery", contName, cName, mod.Name);
            }
            else if (category == "scenery" && location == null)
            {
                return _fileSystem.Path.Combine(basePath, "Scenery", "Unsorted", mod.Name);
            }
            else if (category == "aircraft")
            {
                var safeManufacturer = SanitizePathSegment(mod.Manufacturer);
                return !string.IsNullOrEmpty(safeManufacturer) 
                    ? _fileSystem.Path.Combine(basePath, "Aircraft", safeManufacturer, mod.Name)
                    : _fileSystem.Path.Combine(basePath, "Aircraft", mod.Name);
            }
            else if (category == "livery")
            {
                return _fileSystem.Path.Combine(basePath, "Liveries", mod.Name);
            }
            else if (category == "utility")
            {
                return _fileSystem.Path.Combine(basePath, "Utilities", mod.Name);
            }
            else
            {
                return _fileSystem.Path.Combine(basePath, "Other", mod.Name);
            }
        }

        public int ExecuteMove(
            List<Mod> mods,
            string sourcePath,
            bool dryRun = false,
            Action<string>? logCallback = null,
            string? targetBasePath = null,
            Action<OperationProgress>? richProgress = null,
            CancellationToken cancellationToken = default)
        {
            int movedCount = 0;
            if (!dryRun)
            {
                _lastMoveBatch.Clear();
            }

            var eligibleCount = Math.Max(1, mods.Count(m => m.CanMove));
            int processedEligible = 0;
            bool includeCompanions = _settings?.IncludeCompanionFiles ?? true;

            foreach (var mod in mods)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(mod.TargetPath)) continue;

                if (mod.IsSkipped)
                {
                    logCallback?.Invoke($"Skipping {mod.Name} (marked as Skip by user)");
                    continue;
                }

                if (mod.IsConflict && !mod.IsConflictResolved)
                {
                    logCallback?.Invoke($"Skipping {mod.Name} - Unresolved conflict: {mod.ConflictReason}");
                    continue;
                }

                processedEligible++;
                int pct = (int)Math.Round(processedEligible * 100.0 / eligibleCount);
                richProgress?.Invoke(new OperationProgress(
                    dryRun ? "Simulating Dry-Run Move" : "Moving & Organizing Mods",
                    $"{mod.Name} ({processedEligible} of {eligibleCount})",
                    processedEligible,
                    eligibleCount,
                    pct));

                if (dryRun)
                {
                    logCallback?.Invoke($"[DRY RUN] Would move {mod.Name} -> {mod.TargetPath}");
                    continue;
                }

                try
                {
                    var originalSourcePath = mod.Path;
                    var wrapperDir = GetDedicatedWrapperDirectory(originalSourcePath, sourcePath)
                        ?? (!string.IsNullOrEmpty(targetBasePath) ? GetDedicatedWrapperDirectory(originalSourcePath, GetStagingPath(targetBasePath)) : null);

                    bool shouldRemoveExisting = mod.IsUpdate || mod.HasSameVersion || mod.Resolution == ConflictResolution.ReplaceTarget;

                    // 1. Always remove old/conflicting installations completely FIRST before creating/moving the new mod.
                    if (mod.Resolution == ConflictResolution.ReplaceTarget)
                    {
                        foreach (var conflictingTarget in mod.ConflictingTargetMods)
                        {
                            if (!string.IsNullOrEmpty(conflictingTarget.Path) && _fileSystem.Directory.Exists(conflictingTarget.Path))
                            {
                                logCallback?.Invoke($"Removing conflicting target mod '{conflictingTarget.Name}' at {conflictingTarget.Path}");
                                DeleteDirectorySafe(conflictingTarget.Path);
                                if (!string.IsNullOrEmpty(targetBasePath))
                                {
                                    CleanupEmptyParentDirectories(conflictingTarget.Path, targetBasePath, logCallback, conflictingTarget.Name);
                                }
                            }
                        }
                    }

                    if (shouldRemoveExisting)
                    {
                        var oldPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        if (!string.IsNullOrEmpty(mod.ExistingInstalledPath))
                        {
                            oldPaths.Add(mod.ExistingInstalledPath);
                        }
                        foreach (var p in mod.ExistingInstalledPaths)
                        {
                            if (!string.IsNullOrEmpty(p)) oldPaths.Add(p);
                        }

                        foreach (var oldPath in oldPaths)
                        {
                            if (_fileSystem.Directory.Exists(oldPath))
                            {
                                logCallback?.Invoke($"Removing old installation at {oldPath} for {mod.Name}");
                                DeleteDirectorySafe(oldPath);
                                if (!string.IsNullOrEmpty(targetBasePath) &&
                                    !string.Equals(oldPath, mod.TargetPath, StringComparison.OrdinalIgnoreCase))
                                {
                                    CleanupEmptyParentDirectories(oldPath, targetBasePath, logCallback, mod.Name);
                                }
                            }
                        }
                    }

                    if (_fileSystem.Directory.Exists(mod.TargetPath))
                    {
                        if (shouldRemoveExisting)
                        {
                            var reason = mod.Resolution == ConflictResolution.ReplaceTarget
                                ? "Replace Target"
                                : (mod.IsUpdate ? "Update" : "Same Version");
                            logCallback?.Invoke($"Removing existing target folder before installing {mod.Name} ({reason})");
                            DeleteDirectorySafe(mod.TargetPath);
                        }
                        else
                        {
                            logCallback?.Invoke($"Skipping {mod.Name} - Target exists");
                            continue;
                        }
                    }

                    // 2. Create parent directory and move new mod cleanly into place.
                    var targetDir = _fileSystem.Path.GetDirectoryName(mod.TargetPath);
                    if (!string.IsNullOrEmpty(targetDir))
                    {
                        _fileSystem.Directory.CreateDirectory(targetDir);
                    }

                    MoveDirectorySafe(originalSourcePath, mod.TargetPath);

                    // 3. Bundle companion files (manual.pdf, README.txt, Docs, etc.) from dedicated wrapper folder
                    if (includeCompanions && !string.IsNullOrEmpty(wrapperDir) && _fileSystem.Directory.Exists(wrapperDir))
                    {
                        BundleCompanionFilesFromWrapper(wrapperDir, mod.TargetPath, logCallback);
                    }

                    movedCount++;
                    _lastMoveBatch.Add(new MoveRecord(mod.Name, originalSourcePath, mod.TargetPath));

                    // Automatically create/refresh Community junction when Community folder is configured and distinct from Target storage
                    string? communityPath = _settings?.CommunityPath;
                    if (!string.IsNullOrWhiteSpace(communityPath) &&
                        (_settings?.AutoLinkNewMods ?? true) &&
                        (string.IsNullOrWhiteSpace(targetBasePath) || !PathsEqual(communityPath, targetBasePath)))
                    {
                        var installedProxy = new Mod(mod.TargetPath, _fileSystem.DirectoryInfo.New(mod.TargetPath).Name);
                        var (linkedOk, linkMsg) = _linker.LinkMod(installedProxy, communityPath);
                        if (linkedOk) logCallback?.Invoke(linkMsg);
                    }

                    var actionType = mod.Resolution == ConflictResolution.ReplaceTarget
                        ? "Replace"
                        : (mod.IsUpdate ? "Update" : "Install");
                    var verSummary = mod.IsUpdate && !string.IsNullOrEmpty(mod.TargetVersion)
                        ? $"v{mod.TargetVersion} -> v{mod.PackageVersion}"
                        : $"v{mod.PackageVersion}";
                    _historyLog.Record(new ModHistoryEntry
                    {
                        TimestampUtc = DateTime.UtcNow,
                        Action = actionType,
                        ModName = mod.Name,
                        Category = mod.Category,
                        VersionInfo = verSummary,
                        Icao = mod.PrimaryAirportCode,
                        TargetPath = mod.TargetPath
                    });

                    CleanupEmptyParentDirectories(originalSourcePath, sourcePath, logCallback, mod.Name);
                    if (!string.IsNullOrEmpty(targetBasePath))
                    {
                        CleanupStagingIfNeeded(originalSourcePath, targetBasePath, logCallback, mod.Name);
                    }
                }
                catch (Exception ex)
                {
                    logCallback?.Invoke($"Error moving {mod.Name}: {ex.Message}");
                }
            }

            if (!dryRun && movedCount > 0)
            {
                _installedCache.Invalidate();
                if (!string.IsNullOrWhiteSpace(_settings?.CommunityPath))
                {
                    _linker.CleanBrokenLinks(_settings.CommunityPath);
                }
            }
            return movedCount;
        }

        public int UndoLastMove(string targetBasePath, Action<string>? logCallback = null)
        {
            if (_lastMoveBatch.Count == 0) return 0;

            int restored = 0;
            for (int i = _lastMoveBatch.Count - 1; i >= 0; i--)
            {
                var record = _lastMoveBatch[i];
                try
                {
                    if (!_fileSystem.Directory.Exists(record.MovedTargetPath))
                    {
                        logCallback?.Invoke($"Cannot undo {record.ModName}: no longer at {record.MovedTargetPath}");
                        continue;
                    }

                    var restoreParent = _fileSystem.Path.GetDirectoryName(record.OriginalSourcePath);
                    if (!string.IsNullOrEmpty(restoreParent))
                    {
                        _fileSystem.Directory.CreateDirectory(restoreParent);
                    }

                    MoveDirectorySafe(record.MovedTargetPath, record.OriginalSourcePath);
                    if (!string.IsNullOrEmpty(targetBasePath))
                    {
                        CleanupEmptyParentDirectories(record.MovedTargetPath, targetBasePath, logCallback, record.ModName);
                    }
                    logCallback?.Invoke($"Restored {record.ModName} back to {record.OriginalSourcePath}");
                    _historyLog.Record(new ModHistoryEntry
                    {
                        TimestampUtc = DateTime.UtcNow,
                        Action = "Undo",
                        ModName = record.ModName,
                        Category = string.Empty,
                        VersionInfo = string.Empty,
                        Icao = string.Empty,
                        TargetPath = record.OriginalSourcePath
                    });
                    restored++;
                }
                catch (Exception ex)
                {
                    logCallback?.Invoke($"Failed to undo {record.ModName}: {ex.Message}");
                }
            }

            _lastMoveBatch.Clear();
            if (restored > 0)
            {
                _installedCache.Invalidate();
                if (!string.IsNullOrWhiteSpace(_settings?.CommunityPath))
                {
                    _linker.CleanBrokenLinks(_settings.CommunityPath);
                }
            }
            return restored;
        }

        private bool PathsEqual(string a, string b)
        {
            var na = _fileSystem.Path.GetFullPath(a).TrimEnd('\\', '/');
            var nb = _fileSystem.Path.GetFullPath(b).TrimEnd('\\', '/');
            return string.Equals(na, nb, StringComparison.OrdinalIgnoreCase);
        }

        private void BundleCompanionFilesFromWrapper(string wrapperDir, string installedModTargetDir, Action<string>? logCallback)
        {
            try
            {
                bool otherModsStillInWrapper = ContainsAnyModManifest(wrapperDir);
                var companions = GetWrapperCompanionEntries(wrapperDir, string.Empty);

                foreach (var entry in companions)
                {
                    if (_fileSystem.File.Exists(entry))
                    {
                        var fileName = _fileSystem.Path.GetFileName(entry);
                        var destPath = _fileSystem.Path.Combine(installedModTargetDir, fileName);
                        if (_fileSystem.File.Exists(destPath))
                        {
                            var docsDir = _fileSystem.Path.Combine(installedModTargetDir, "_Documentation");
                            _fileSystem.Directory.CreateDirectory(docsDir);
                            destPath = _fileSystem.Path.Combine(docsDir, fileName);
                        }

                        if (otherModsStillInWrapper)
                        {
                            _fileSystem.File.Copy(entry, destPath, overwrite: true);
                        }
                        else
                        {
                            if (_fileSystem.File.Exists(destPath)) _fileSystem.File.Delete(destPath);
                            MoveFileSafe(entry, destPath);
                        }
                        logCallback?.Invoke($"Bundled companion file '{fileName}' with mod.");
                    }
                    else if (_fileSystem.Directory.Exists(entry))
                    {
                        var dirName = _fileSystem.DirectoryInfo.New(entry).Name;
                        var destSubDir = _fileSystem.Path.Combine(installedModTargetDir, dirName);
                        if (_fileSystem.Directory.Exists(destSubDir))
                        {
                            destSubDir = _fileSystem.Path.Combine(installedModTargetDir, "_Documentation", dirName);
                        }

                        if (otherModsStillInWrapper)
                        {
                            CopyDirectoryRecursive(entry, destSubDir);
                        }
                        else
                        {
                            MoveDirectorySafe(entry, destSubDir);
                        }
                        logCallback?.Invoke($"Bundled companion folder '{dirName}' with mod.");
                    }
                }
            }
            catch (Exception ex)
            {
                logCallback?.Invoke($"Note: Could not bundle companion file from {wrapperDir}: {ex.Message}");
            }
        }

        public bool DeleteSourceMod(Mod mod, string sourcePath, Action<string>? logCallback = null)
        {
            if (string.IsNullOrEmpty(mod.Path) || !IsSubPathOf(mod.Path, sourcePath))
            {
                logCallback?.Invoke($"Refusing to delete {mod.Name}: path is outside source directory.");
                return false;
            }

            try
            {
                if (_fileSystem.Directory.Exists(mod.Path))
                {
                    logCallback?.Invoke($"Deleting {mod.Name} from source ({mod.Path})...");
                    DeleteDirectorySafe(mod.Path);
                    CleanupEmptyParentDirectories(mod.Path, sourcePath, logCallback, mod.Name);
                }
                return true;
            }
            catch (Exception ex)
            {
                logCallback?.Invoke($"Error deleting {mod.Name} from source: {ex.Message}");
                return false;
            }
        }

        private string GetOptimalExtractionRoot(string sourcePath, string targetBasePath)
        {
            if (string.IsNullOrEmpty(targetBasePath)) return sourcePath;

            try
            {
                var sourceRoot = _fileSystem.Path.GetPathRoot(_fileSystem.Path.GetFullPath(sourcePath));
                var targetRoot = _fileSystem.Path.GetPathRoot(_fileSystem.Path.GetFullPath(targetBasePath));

                // When Source and Target are on different drives (e.g. C:\Downloads -> D:\MSFS\Community),
                // stage extraction directly on the Target drive so moving to Target is an instant rename!
                if (!string.Equals(sourceRoot, targetRoot, StringComparison.OrdinalIgnoreCase))
                {
                    var stagingDir = GetStagingPath(targetBasePath);
                    _fileSystem.Directory.CreateDirectory(stagingDir);
                    return stagingDir;
                }
            }
            catch { }

            return sourcePath;
        }

        private string GetStagingPath(string basePath) => _fileSystem.Path.Combine(basePath, ".aeromodsort_staging");

        private void CleanupStagingIfNeeded(string movedPath, string targetBasePath, Action<string>? logCallback, string modName)
        {
            var stagingDir = GetStagingPath(targetBasePath);
            if (!_fileSystem.Directory.Exists(stagingDir)) return;

            if (IsSubPathOf(movedPath, stagingDir))
            {
                CleanupEmptyParentDirectories(movedPath, stagingDir, logCallback, modName);
                try
                {
                    if (_fileSystem.Directory.Exists(stagingDir) &&
                        _fileSystem.Directory.GetFileSystemEntries(stagingDir).Length == 0)
                    {
                        _fileSystem.Directory.Delete(stagingDir);
                    }
                }
                catch { }
            }
        }

        private void CleanupEmptyParentDirectories(string movedOrDeletedPath, string rootBoundaryPath, Action<string>? logCallback, string modName)
        {
            if (string.IsNullOrEmpty(rootBoundaryPath)) return;

            try
            {
                var parentDir = _fileSystem.Path.GetDirectoryName(movedOrDeletedPath);
                while (!string.IsNullOrEmpty(parentDir) && IsSubPathOf(parentDir, rootBoundaryPath))
                {
                    if (_fileSystem.Directory.Exists(parentDir) && _fileSystem.Directory.GetFileSystemEntries(parentDir).Length == 0)
                    {
                        logCallback?.Invoke($"Removing empty parent directory {parentDir}");
                        _fileSystem.Directory.Delete(parentDir);
                        parentDir = _fileSystem.Path.GetDirectoryName(parentDir);
                    }
                    else
                    {
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                logCallback?.Invoke($"Failed to cleanup parent directory for {modName}: {ex.Message}");
            }
        }

        public void DeleteDirectorySafe(string directoryPath, bool allowRecycleBin = true)
        {
            if (!_fileSystem.Directory.Exists(directoryPath)) return;

            bool useRecycleBin = allowRecycleBin && (_settings?.UseRecycleBin ?? true) && _fileSystem is System.IO.Abstractions.FileSystem;
            if (useRecycleBin)
            {
                try
                {
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(
                        directoryPath,
                        UIOption.OnlyErrorDialogs,
                        RecycleOption.SendToRecycleBin);
                    return;
                }
                catch
                {
                    // Fall back to standard delete if Recycle Bin is unavailable on the drive (e.g., network/RAM drive)
                }
            }

            try
            {
                foreach (var file in _fileSystem.Directory.GetFiles(directoryPath, "*", SearchOption.AllDirectories))
                {
                    var attrs = _fileSystem.File.GetAttributes(file);
                    if ((attrs & FileAttributes.ReadOnly) != 0)
                    {
                        _fileSystem.File.SetAttributes(file, attrs & ~FileAttributes.ReadOnly);
                    }
                }
            }
            catch { }

            _fileSystem.Directory.Delete(directoryPath, recursive: true);
        }

        private void DeleteFileSafe(string filePath)
        {
            if (!_fileSystem.File.Exists(filePath)) return;

            bool useRecycleBin = (_settings?.UseRecycleBin ?? true) && _fileSystem is System.IO.Abstractions.FileSystem;
            if (useRecycleBin)
            {
                try
                {
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(
                        filePath,
                        UIOption.OnlyErrorDialogs,
                        RecycleOption.SendToRecycleBin);
                    return;
                }
                catch { }
            }

            try
            {
                var attrs = _fileSystem.File.GetAttributes(filePath);
                if ((attrs & FileAttributes.ReadOnly) != 0)
                {
                    _fileSystem.File.SetAttributes(filePath, attrs & ~FileAttributes.ReadOnly);
                }
                _fileSystem.File.Delete(filePath);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to delete file {filePath}: {ex.Message}");
            }
        }

        private void MoveFileSafe(string sourceFile, string destFile)
        {
            var sourceRoot = _fileSystem.Path.GetPathRoot(_fileSystem.Path.GetFullPath(sourceFile));
            var destRoot = _fileSystem.Path.GetPathRoot(_fileSystem.Path.GetFullPath(destFile));

            if (string.Equals(sourceRoot, destRoot, StringComparison.OrdinalIgnoreCase))
            {
                _fileSystem.File.Move(sourceFile, destFile);
            }
            else
            {
                _fileSystem.File.Copy(sourceFile, destFile, overwrite: true);
                _fileSystem.File.Delete(sourceFile);
            }
        }

        public void MoveDirectorySafe(string sourceDir, string targetDir)
        {
            var sourceRoot = _fileSystem.Path.GetPathRoot(_fileSystem.Path.GetFullPath(sourceDir));
            var targetRoot = _fileSystem.Path.GetPathRoot(_fileSystem.Path.GetFullPath(targetDir));

            if (string.Equals(sourceRoot, targetRoot, StringComparison.OrdinalIgnoreCase))
            {
                _fileSystem.Directory.Move(sourceDir, targetDir);
                return;
            }

            CopyDirectoryRecursive(sourceDir, targetDir);
            DeleteDirectorySafe(sourceDir, allowRecycleBin: false);
        }

        private void CopyDirectoryRecursive(string sourceDir, string targetDir)
        {
            _fileSystem.Directory.CreateDirectory(targetDir);

            foreach (var filePath in _fileSystem.Directory.GetFiles(sourceDir))
            {
                var destFile = _fileSystem.Path.Combine(targetDir, _fileSystem.Path.GetFileName(filePath));
                _fileSystem.File.Copy(filePath, destFile, overwrite: true);
            }

            foreach (var subDir in _fileSystem.Directory.GetDirectories(sourceDir))
            {
                var destSubDir = _fileSystem.Path.Combine(targetDir, _fileSystem.DirectoryInfo.New(subDir).Name);
                CopyDirectoryRecursive(subDir, destSubDir);
            }
        }

        private static string SanitizePathSegment(string? segment)
        {
            if (string.IsNullOrWhiteSpace(segment)) return string.Empty;
            var invalidChars = Path.GetInvalidFileNameChars();
            var cleaned = new string(segment.Where(ch => !invalidChars.Contains(ch)).ToArray()).Trim().TrimEnd('.');
            return cleaned;
        }

        private bool IsSamePath(string pathA, string pathB)
        {
            if (string.IsNullOrEmpty(pathA) || string.IsNullOrEmpty(pathB)) return false;
            var normA = _fileSystem.Path.GetFullPath(pathA).TrimEnd(_fileSystem.Path.DirectorySeparatorChar, _fileSystem.Path.AltDirectorySeparatorChar);
            var normB = _fileSystem.Path.GetFullPath(pathB).TrimEnd(_fileSystem.Path.DirectorySeparatorChar, _fileSystem.Path.AltDirectorySeparatorChar);
            return string.Equals(normA, normB, StringComparison.OrdinalIgnoreCase);
        }

        private bool IsSubPathOf(string path, string basePath)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(basePath)) return false;
            var normalizedPath = _fileSystem.Path.GetFullPath(path).TrimEnd(_fileSystem.Path.DirectorySeparatorChar, _fileSystem.Path.AltDirectorySeparatorChar);
            var normalizedBasePath = _fileSystem.Path.GetFullPath(basePath).TrimEnd(_fileSystem.Path.DirectorySeparatorChar, _fileSystem.Path.AltDirectorySeparatorChar);
            return normalizedPath.StartsWith(normalizedBasePath + _fileSystem.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
    }
}
