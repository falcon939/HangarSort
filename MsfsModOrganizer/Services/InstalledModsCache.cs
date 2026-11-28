using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text.Json;
using MsfsModOrganizer.Models;

namespace MsfsModOrganizer.Services
{
    public class CachedInstalledModEntry
    {
        public string Path { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public long ManifestTicksUtc { get; set; }
        public long LayoutTicksUtc { get; set; }
        public string ContentType { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Creator { get; set; } = string.Empty;
        public string Manufacturer { get; set; } = string.Empty;
        public string PackageVersion { get; set; } = "0.0.0";
        public string SimVersion { get; set; } = "2020";
        public string Category { get; set; } = "other";
        public long TotalPackageSizeBytes { get; set; }
        public string ReleaseNotes { get; set; } = string.Empty;
        public string ThumbnailPath { get; set; } = string.Empty;
        public bool HasLayoutIssue { get; set; }
        public string LayoutIssueReason { get; set; } = string.Empty;
        public List<string> AirportCodes { get; set; } = new();
        public List<string> Dependencies { get; set; } = new();
        public List<string> CompanionFiles { get; set; } = new();
    }

    public class InstalledModsCacheDocument
    {
        public string TargetBasePath { get; set; } = string.Empty;
        public List<CachedInstalledModEntry> Entries { get; set; } = new();
    }

    /// <summary>
    /// Shared two-tier (in-memory + persistent JSON) cache of installed mods in the Target directory.
    /// Used by both Manage Installed Mods and Scan &amp; Analyze so large Community folders load in milliseconds.
    /// </summary>
    public class InstalledModsCache
    {
        public static readonly string DEFAULT_CACHE_FILE = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".msfs_mod_organizer", "installed_mods_cache_v3.json");

        private readonly IFileSystem _fileSystem;
        private readonly string _cacheFilePath;
        private readonly object _sync = new();

        private string _inMemoryTargetRoot = string.Empty;
        private List<CachedInstalledModEntry>? _inMemoryEntries;

        public InstalledModsCache(IFileSystem? fileSystem = null, string? cacheFilePath = null)
        {
            _fileSystem = fileSystem ?? new FileSystem();
            _cacheFilePath = cacheFilePath ?? DEFAULT_CACHE_FILE;
        }

        public void Invalidate()
        {
            lock (_sync)
            {
                _inMemoryEntries = null;
            }
        }

        public List<Mod> GetInstalledMods(
            string targetBasePath,
            IModDatabase? db,
            OverrideManager overrides,
            bool forceFullRescan = false,
            int maxDepth = 6)
        {
            if (string.IsNullOrWhiteSpace(targetBasePath) || !_fileSystem.Directory.Exists(targetBasePath))
            {
                return new List<Mod>();
            }

            var normalizedTarget = NormalizePath(targetBasePath);

            lock (_sync)
            {
                // 1. Load previous in-memory or persistent disk cache to reuse all unchanged mod entries
                var previousByPath = new Dictionary<string, CachedInstalledModEntry>(StringComparer.OrdinalIgnoreCase);
                if (!forceFullRescan)
                {
                    if (_inMemoryEntries != null && string.Equals(_inMemoryTargetRoot, normalizedTarget, StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var e in _inMemoryEntries) previousByPath[NormalizePath(e.Path)] = e;
                    }
                    else
                    {
                        var diskDoc = LoadDiskCache();
                        if (diskDoc != null && string.Equals(NormalizePath(diskDoc.TargetBasePath), normalizedTarget, StringComparison.OrdinalIgnoreCase))
                        {
                            foreach (var e in diskDoc.Entries) previousByPath[NormalizePath(e.Path)] = e;
                        }
                    }
                }

                // 2. Fast directory walk that stops immediately upon finding manifest.json (never enters SimObjects/textures)
                // Detects externally added/removed/modified mods in a few milliseconds while reusing cached metadata/sizes!
                var modPaths = DiscoverModDirectoriesFast(targetBasePath, maxDepth);
                var categorizer = new ModCategorizer(db, _fileSystem);
                var updatedEntries = new List<CachedInstalledModEntry>(modPaths.Count);
                bool anyChanged = previousByPath.Count != modPaths.Count;

                foreach (var modDir in modPaths)
                {
                    var normModDir = NormalizePath(modDir);
                    var manifestPath = _fileSystem.Path.Combine(modDir, "manifest.json");
                    var layoutPath = _fileSystem.Path.Combine(modDir, "layout.json");

                    long manifestTicks = GetLastWriteTicksSafe(manifestPath);
                    long layoutTicks = GetLastWriteTicksSafe(layoutPath);

                    if (!forceFullRescan &&
                        previousByPath.TryGetValue(normModDir, out var cached) &&
                        cached.ManifestTicksUtc == manifestTicks &&
                        cached.LayoutTicksUtc == layoutTicks)
                    {
                        updatedEntries.Add(cached);
                        continue;
                    }

                    anyChanged = true;
                    var built = BuildCacheEntry(modDir, manifestTicks, layoutTicks, categorizer);
                    updatedEntries.Add(built);
                }

                _inMemoryTargetRoot = normalizedTarget;
                _inMemoryEntries = updatedEntries;

                if (anyChanged || forceFullRescan)
                {
                    SaveDiskCache(new InstalledModsCacheDocument
                    {
                        TargetBasePath = normalizedTarget,
                        Entries = updatedEntries
                    });
                }

                return MaterializeMods(updatedEntries, db, overrides);
            }
        }

        private CachedInstalledModEntry BuildCacheEntry(
            string modDir,
            long manifestTicks,
            long layoutTicks,
            ModCategorizer categorizer)
        {
            var dirName = _fileSystem.DirectoryInfo.New(modDir).Name;
            var mod = new Mod(modDir, dirName);
            mod.LoadMetadata(_fileSystem);

            var (category, location) = categorizer.Categorize(mod);
            mod.Category = category;

            if (location != null && location.Ident != "CITY" && !string.IsNullOrEmpty(location.Ident))
            {
                var code = !string.IsNullOrEmpty(location.Icao) ? location.Icao : location.Ident;
                if (!mod.AirportCodes.Contains(code))
                {
                    mod.AirportCodes.Add(code);
                }
            }

            var (layoutValid, layoutReason) = LayoutGenerator.ValidateLayout(modDir, _fileSystem);
            long packageBytes = mod.TotalPackageSizeBytes;
            if (packageBytes <= 0)
            {
                packageBytes = EstimateSizeFast(modDir);
            }

            return new CachedInstalledModEntry
            {
                Path = modDir,
                Name = dirName,
                ManifestTicksUtc = manifestTicks,
                LayoutTicksUtc = layoutTicks,
                ContentType = mod.ContentType,
                Title = mod.Title,
                Creator = mod.Creator,
                Manufacturer = mod.Manufacturer,
                PackageVersion = mod.PackageVersion,
                SimVersion = mod.SimVersion,
                Category = mod.Category,
                TotalPackageSizeBytes = packageBytes,
                ReleaseNotes = mod.ReleaseNotes,
                ThumbnailPath = mod.ThumbnailPath,
                HasLayoutIssue = !layoutValid,
                LayoutIssueReason = layoutReason,
                AirportCodes = new List<string>(mod.AirportCodes),
                Dependencies = new List<string>(mod.Dependencies),
                CompanionFiles = new List<string>(mod.CompanionFiles)
            };
        }

        private long EstimateSizeFast(string modDir)
        {
            // Fast path: sum byte sizes directly from layout.json without walking tens of thousands of files on disk!
            var layoutPath = _fileSystem.Path.Combine(modDir, "layout.json");
            if (_fileSystem.File.Exists(layoutPath))
            {
                try
                {
                    var json = _fileSystem.File.ReadAllText(layoutPath);
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
                    {
                        long sum = 0;
                        foreach (var item in content.EnumerateArray())
                        {
                            if (item.TryGetProperty("size", out var sz) && sz.TryGetInt64(out long bytes))
                            {
                                sum += bytes;
                            }
                        }
                        if (sum > 0) return sum;
                    }
                }
                catch { }
            }

            try
            {
                long total = 0;
                foreach (var f in _fileSystem.Directory.GetFiles(modDir, "*", SearchOption.AllDirectories))
                {
                    total += _fileSystem.FileInfo.New(f).Length;
                }
                return total;
            }
            catch
            {
                return 0;
            }
        }

        private List<Mod> MaterializeMods(List<CachedInstalledModEntry> entries, IModDatabase? db, OverrideManager overrides)
        {
            var list = new List<Mod>(entries.Count);
            foreach (var e in entries)
            {
                var mod = new Mod(e.Path, e.Name)
                {
                    ContentType = e.ContentType,
                    Title = e.Title,
                    Creator = e.Creator,
                    Manufacturer = e.Manufacturer,
                    PackageVersion = e.PackageVersion,
                    SimVersion = e.SimVersion,
                    Category = e.Category,
                    TotalPackageSizeBytes = e.TotalPackageSizeBytes,
                    ReleaseNotes = e.ReleaseNotes,
                    ThumbnailPath = e.ThumbnailPath,
                    HasLayoutIssue = e.HasLayoutIssue,
                    LayoutIssueReason = e.LayoutIssueReason,
                    AirportCodes = new List<string>(e.AirportCodes)
                };

                mod.Dependencies.AddRange(e.Dependencies);
                mod.CompanionFiles.AddRange(e.CompanionFiles);

                if (mod.HasLayoutIssue && !string.IsNullOrEmpty(mod.LayoutIssueReason))
                {
                    mod.Warnings.Add($"Layout issue: {mod.LayoutIssueReason}");
                }

                // Apply live user overrides (category, manufacturer, icao, ignore_icao_conflict)
                ApplyOverridesToMod(mod, db, overrides);

                if (db != null && mod.AirportCodes.Count > 0)
                {
                    var ap = db.FindAirport(mod.AirportCodes[0]) ?? db.GuessAirportFromCode(mod.AirportCodes[0]);
                    if (ap != null && !string.IsNullOrWhiteSpace(ap.CountryCode))
                    {
                        mod.CountryCode = ap.CountryCode.ToUpperInvariant();
                        mod.CountryName = db.GetCountryName(ap.CountryCode);
                    }
                }

                list.Add(mod);
            }
            return list;
        }

        public static void ApplyOverridesToMod(Mod mod, IModDatabase? db, OverrideManager overrides)
        {
            var overrideMan = overrides.GetOverride(mod.Name, "manufacturer");
            if (overrideMan != null) mod.Manufacturer = overrideMan;

            var overrideIcao = overrides.GetOverride(mod.Name, "icao");
            if (overrideIcao != null)
            {
                if (overrideIcao == "")
                {
                    mod.AirportCodes = new List<string>();
                }
                else
                {
                    mod.AirportCodes = new List<string> { overrideIcao };
                    if (db?.FindAirport(overrideIcao) != null || db?.GuessAirportFromCode(overrideIcao) != null)
                    {
                        mod.Category = "scenery";
                    }
                }
            }

            var overrideCat = overrides.GetOverride(mod.Name, "category");
            if (!string.IsNullOrEmpty(overrideCat))
            {
                mod.Category = overrideCat.ToLowerInvariant();
            }

            var ignoreConflict = overrides.GetOverride(mod.Name, "ignore_icao_conflict");
            mod.IgnoreIcaoConflict = string.Equals(ignoreConflict, "true", StringComparison.OrdinalIgnoreCase);
        }

        private List<string> DiscoverModDirectoriesFast(string rootPath, int maxDepth)
        {
            var dirs = new List<string>();

            void Walk(string currentPath, int depth)
            {
                if (depth > maxDepth) return;
                try
                {
                    if (_fileSystem.File.Exists(_fileSystem.Path.Combine(currentPath, "manifest.json")))
                    {
                        dirs.Add(currentPath);
                        return;
                    }

                    foreach (var subDir in _fileSystem.Directory.GetDirectories(currentPath))
                    {
                        var name = _fileSystem.DirectoryInfo.New(subDir).Name;
                        if (name.StartsWith('.')) continue;
                        Walk(subDir, depth + 1);
                    }
                }
                catch { }
            }

            Walk(rootPath, 0);
            return dirs;
        }

        private long GetLastWriteTicksSafe(string filePath)
        {
            try
            {
                if (_fileSystem.File.Exists(filePath))
                {
                    return _fileSystem.FileInfo.New(filePath).LastWriteTimeUtc.Ticks;
                }
            }
            catch { }
            return 0;
        }

        private InstalledModsCacheDocument? LoadDiskCache()
        {
            if (_fileSystem is not FileSystem) return null; // Keep unit tests isolated unless explicit cache file supplied
            try
            {
                if (_fileSystem.File.Exists(_cacheFilePath))
                {
                    var json = _fileSystem.File.ReadAllText(_cacheFilePath);
                    return JsonSerializer.Deserialize<InstalledModsCacheDocument>(json);
                }
            }
            catch { }
            return null;
        }

        private void SaveDiskCache(InstalledModsCacheDocument doc)
        {
            if (_fileSystem is not FileSystem && _cacheFilePath == DEFAULT_CACHE_FILE) return;
            try
            {
                var dir = _fileSystem.Path.GetDirectoryName(_cacheFilePath);
                if (!string.IsNullOrEmpty(dir) && !_fileSystem.Directory.Exists(dir))
                {
                    _fileSystem.Directory.CreateDirectory(dir);
                }
                var json = JsonSerializer.Serialize(doc);
                _fileSystem.File.WriteAllText(_cacheFilePath, json);
            }
            catch { }
        }

        private string NormalizePath(string path)
        {
            return _fileSystem.Path.GetFullPath(path)
                .TrimEnd(_fileSystem.Path.DirectorySeparatorChar, _fileSystem.Path.AltDirectorySeparatorChar);
        }
    }
}
