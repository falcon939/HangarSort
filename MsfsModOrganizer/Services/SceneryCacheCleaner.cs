using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Abstractions;
using System.Linq;

namespace MsfsModOrganizer.Services
{
    public sealed class SceneryIndexLocation
    {
        public string SimLabel { get; init; } = string.Empty;
        public string FolderPath { get; init; } = string.Empty;
        public int IndexFileCount { get; init; }
        public long TotalBytes { get; init; }

        public string FormattedSize
        {
            get
            {
                if (TotalBytes <= 0) return "0 KB";
                double kb = TotalBytes / 1024.0;
                if (kb < 1024) return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{kb:0.0} KB");
                return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{kb / 1024.0:0.00} MB");
            }
        }
    }

    /// <summary>
    /// Discovers and safely clears MSFS 2020 &amp; 2024 SceneryIndexes (.dat) caches across MS Store and Steam.
    /// MSFS automatically regenerates clean SceneryIndexes on next startup, resolving elevation/order glitches after updates.
    /// </summary>
    public static class SceneryCacheCleaner
    {
        public static bool IsSimulatorRunning()
        {
            try
            {
                return Process.GetProcessesByName("FlightSimulator2024").Length > 0 ||
                       Process.GetProcessesByName("FlightSimulator").Length > 0;
            }
            catch
            {
                return false;
            }
        }

        public static List<SceneryIndexLocation> DiscoverSceneryIndexFolders(
            IFileSystem? fileSystem = null,
            string? localAppDataOverride = null,
            string? appDataOverride = null)
        {
            var fs = fileSystem ?? new FileSystem();
            var locations = new List<SceneryIndexLocation>();

            string localAppData = localAppDataOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string appData = appDataOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

            var candidates = new List<(string Label, string Path)>();

            if (!string.IsNullOrWhiteSpace(localAppData))
            {
                candidates.Add(("MSFS 2024 (MS Store)", fs.Path.Combine(localAppData, "Packages", MsfsLauncher.Msfs2024StorePackage, "LocalCache", "SceneryIndexes")));
                candidates.Add(("MSFS 2020 (MS Store)", fs.Path.Combine(localAppData, "Packages", MsfsLauncher.Msfs2020StorePackage, "LocalCache", "SceneryIndexes")));
            }

            if (!string.IsNullOrWhiteSpace(appData))
            {
                candidates.Add(("MSFS 2024 (Steam)", fs.Path.Combine(appData, "Microsoft Flight Simulator 2024", "SceneryIndexes")));
                candidates.Add(("MSFS 2020 (Steam)", fs.Path.Combine(appData, "Microsoft Flight Simulator", "SceneryIndexes")));
            }

            foreach (var (label, folder) in candidates)
            {
                if (!fs.Directory.Exists(folder)) continue;

                try
                {
                    var datFiles = fs.Directory.GetFiles(folder, "*.dat", SearchOption.TopDirectoryOnly);
                    long bytes = 0;
                    foreach (var f in datFiles)
                    {
                        try { bytes += fs.FileInfo.New(f).Length; } catch { }
                    }

                    locations.Add(new SceneryIndexLocation
                    {
                        SimLabel = label,
                        FolderPath = folder,
                        IndexFileCount = datFiles.Length,
                        TotalBytes = bytes
                    });
                }
                catch
                {
                    // Skip inaccessible folders
                }
            }

            return locations;
        }

        public static (int DeletedFiles, long FreedBytes) ClearSceneryIndexes(
            IEnumerable<SceneryIndexLocation> locations,
            IFileSystem? fileSystem = null)
        {
            var fs = fileSystem ?? new FileSystem();
            int deleted = 0;
            long freed = 0;

            foreach (var loc in locations)
            {
                if (string.IsNullOrWhiteSpace(loc.FolderPath) || !fs.Directory.Exists(loc.FolderPath))
                    continue;

                try
                {
                    foreach (var datFile in fs.Directory.GetFiles(loc.FolderPath, "*.dat", SearchOption.TopDirectoryOnly))
                    {
                        try
                        {
                            long len = fs.FileInfo.New(datFile).Length;
                            fs.File.Delete(datFile);
                            deleted++;
                            freed += len;
                        }
                        catch
                        {
                            // Skip locked file
                        }
                    }
                }
                catch { }
            }

            return (deleted, freed);
        }
    }
}
