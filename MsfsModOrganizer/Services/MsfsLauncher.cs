using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using Microsoft.Win32;

namespace MsfsModOrganizer.Services
{
    public sealed class MsfsInstallationOption
    {
        public string DisplayName { get; init; } = string.Empty;
        public string SimVersion { get; init; } = string.Empty;
        public string Platform { get; init; } = string.Empty;
        public string LaunchTarget { get; init; } = string.Empty;
    }

    /// <summary>
    /// Auto-detects and launches Microsoft Flight Simulator 2020 &amp; 2024
    /// across MS Store / Xbox App, Steam, and custom executable paths.
    /// </summary>
    public static class MsfsLauncher
    {
        public const string Msfs2024StorePackage = "Microsoft.Limitless_8wekyb3d8bbwe";
        public const string Msfs2020StorePackage = "Microsoft.FlightSimulator_8wekyb3d8bbwe";
        public const string Msfs2024SteamAppId = "2537590";
        public const string Msfs2020SteamAppId = "1250410";

        public static List<MsfsInstallationOption> DetectInstallations(
            IFileSystem? fileSystem = null,
            string? localAppDataOverride = null,
            string? appDataOverride = null,
            IEnumerable<string>? steamAppsOverrides = null)
        {
            var fs = fileSystem ?? new FileSystem();
            var results = new List<MsfsInstallationOption>();

            string localAppData = localAppDataOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string appData = appDataOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

            // 1. MS Store / Xbox App (MSFS 2024 & MSFS 2020)
            // Check both %LOCALAPPDATA%\Packages and HKCU AppModel Repository Packages registry for authoritative detection
            var appModelPackages = fileSystem == null ? GetInstalledAppModelPackages() : Array.Empty<string>();

            bool hasStore2024 =
                (!string.IsNullOrWhiteSpace(localAppData) && fs.Directory.Exists(fs.Path.Combine(localAppData, "Packages", Msfs2024StorePackage))) ||
                appModelPackages.Any(p => p.StartsWith("Microsoft.Limitless_", StringComparison.OrdinalIgnoreCase));

            if (hasStore2024)
            {
                results.Add(new MsfsInstallationOption
                {
                    DisplayName = "MSFS 2024 (MS Store / Xbox)",
                    SimVersion = "2024",
                    Platform = "MS Store",
                    LaunchTarget = $"shell:AppsFolder\\{Msfs2024StorePackage}!App"
                });
            }

            bool hasStore2020 =
                (!string.IsNullOrWhiteSpace(localAppData) && fs.Directory.Exists(fs.Path.Combine(localAppData, "Packages", Msfs2020StorePackage))) ||
                appModelPackages.Any(p => p.StartsWith("Microsoft.FlightSimulator_", StringComparison.OrdinalIgnoreCase));

            if (hasStore2020)
            {
                results.Add(new MsfsInstallationOption
                {
                    DisplayName = "MSFS 2020 (MS Store / Xbox)",
                    SimVersion = "2020",
                    Platform = "MS Store",
                    LaunchTarget = $"shell:AppsFolder\\{Msfs2020StorePackage}!App"
                });
            }

            // 2. Steam (check AppData profile folders + Steam library appmanifests)
            var steamAppsDirs = steamAppsOverrides?.ToList() ?? GetSteamAppsDirectories(fs);

            bool hasSteam2024 =
                (!string.IsNullOrWhiteSpace(appData) && fs.Directory.Exists(fs.Path.Combine(appData, "Microsoft Flight Simulator 2024"))) ||
                steamAppsDirs.Any(dir => fs.File.Exists(fs.Path.Combine(dir, $"appmanifest_{Msfs2024SteamAppId}.acf")));

            if (hasSteam2024)
            {
                results.Add(new MsfsInstallationOption
                {
                    DisplayName = "MSFS 2024 (Steam)",
                    SimVersion = "2024",
                    Platform = "Steam",
                    LaunchTarget = $"steam://rungameid/{Msfs2024SteamAppId}"
                });
            }

            bool hasSteam2020 =
                (!string.IsNullOrWhiteSpace(appData) && fs.Directory.Exists(fs.Path.Combine(appData, "Microsoft Flight Simulator"))) ||
                steamAppsDirs.Any(dir => fs.File.Exists(fs.Path.Combine(dir, $"appmanifest_{Msfs2020SteamAppId}.acf")));

            if (hasSteam2020)
            {
                results.Add(new MsfsInstallationOption
                {
                    DisplayName = "MSFS 2020 (Steam)",
                    SimVersion = "2020",
                    Platform = "Steam",
                    LaunchTarget = $"steam://rungameid/{Msfs2020SteamAppId}"
                });
            }

            return results;
        }

        public static string DescribeLaunchTarget(string? launchTarget)
        {
            if (string.IsNullOrWhiteSpace(launchTarget)) return "Not configured";
            var t = launchTarget.Trim();

            if (t.Contains(Msfs2024StorePackage, StringComparison.OrdinalIgnoreCase))
                return "MSFS 2024 (MS Store / Xbox)";
            if (t.Contains(Msfs2020StorePackage, StringComparison.OrdinalIgnoreCase))
                return "MSFS 2020 (MS Store / Xbox)";
            if (t.Contains(Msfs2024SteamAppId, StringComparison.OrdinalIgnoreCase))
                return "MSFS 2024 (Steam)";
            if (t.Contains(Msfs2020SteamAppId, StringComparison.OrdinalIgnoreCase))
                return "MSFS 2020 (Steam)";

            return $"Custom ({Path.GetFileName(t)})";
        }

        private static string[] GetInstalledAppModelPackages()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
                return key?.GetSubKeyNames() ?? Array.Empty<string>();
            }
            catch
            {
                return Array.Empty<string>();
            }
        }

        private static List<string> GetSteamAppsDirectories(IFileSystem fs)
        {
            var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void TryAddSteamRoot(string? root)
            {
                if (string.IsNullOrWhiteSpace(root)) return;
                var steamApps = fs.Path.Combine(root, "steamapps");
                if (fs.Directory.Exists(steamApps))
                {
                    dirs.Add(steamApps);
                    var vdfPath = fs.Path.Combine(steamApps, "libraryfolders.vdf");
                    if (fs.File.Exists(vdfPath))
                    {
                        try
                        {
                            foreach (var line in fs.File.ReadAllLines(vdfPath))
                            {
                                var trimmed = line.Trim();
                                if (trimmed.StartsWith("\"path\"", StringComparison.OrdinalIgnoreCase))
                                {
                                    var parts = trimmed.Split('"');
                                    if (parts.Length >= 4)
                                    {
                                        var libRoot = parts[3].Replace(@"\\", @"\");
                                        var libApps = fs.Path.Combine(libRoot, "steamapps");
                                        if (fs.Directory.Exists(libApps))
                                        {
                                            dirs.Add(libApps);
                                        }
                                    }
                                }
                            }
                        }
                        catch { }
                    }
                }
            }

            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
                TryAddSteamRoot(key?.GetValue("SteamPath") as string);
            }
            catch { }

            TryAddSteamRoot(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
            return dirs.ToList();
        }

        public static (bool Started, string Message) Launch(string launchTarget)
        {
            if (string.IsNullOrWhiteSpace(launchTarget))
            {
                return (false, "Configure or auto-detect MSFS in Settings first.");
            }

            var target = launchTarget.Trim();

            try
            {
                if (target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = target,
                        UseShellExecute = true
                    });
                    return (true, "Launching Microsoft Flight Simulator...");
                }

                if (target.StartsWith("steam://", StringComparison.OrdinalIgnoreCase))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = target,
                        UseShellExecute = true
                    });
                    return (true, "Launching Microsoft Flight Simulator via Steam...");
                }

                if (!File.Exists(target))
                {
                    return (false, $"MSFS executable not found: {target}");
                }

                Process.Start(new ProcessStartInfo
                {
                    FileName = target,
                    WorkingDirectory = Path.GetDirectoryName(target) ?? string.Empty,
                    UseShellExecute = true
                });
                return (true, $"Launching {Path.GetFileName(target)}...");
            }
            catch (Exception ex)
            {
                return (false, $"Failed to launch MSFS: {ex.Message}");
            }
        }
    }
}
