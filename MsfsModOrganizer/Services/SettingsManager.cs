using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MsfsModOrganizer.Services
{
    public class AppSettings
    {
        [JsonPropertyName("source_path")]
        public string SourcePath { get; set; } = string.Empty;

        [JsonPropertyName("target_path")]
        public string TargetPath { get; set; } = string.Empty;

        [JsonPropertyName("community_path")]
        public string CommunityPath { get; set; } = string.Empty;

        [JsonPropertyName("auto_link_new_mods")]
        public bool AutoLinkNewMods { get; set; } = true;

        [JsonPropertyName("launch_app_path")]
        public string LaunchAppPath { get; set; } = string.Empty;

        [JsonPropertyName("msfs_launch_path")]
        public string MsfsLaunchPath { get; set; } = string.Empty;

        [JsonPropertyName("launch_external_with_msfs")]
        public bool LaunchExternalWithMsfs { get; set; } = false;

        [JsonPropertyName("installed_window_left")]
        public double? InstalledWindowLeft { get; set; }

        [JsonPropertyName("installed_window_top")]
        public double? InstalledWindowTop { get; set; }

        [JsonPropertyName("installed_window_width")]
        public double InstalledWindowWidth { get; set; } = 1240;

        [JsonPropertyName("installed_window_height")]
        public double InstalledWindowHeight { get; set; } = 780;

        [JsonPropertyName("installed_window_maximized")]
        public bool InstalledWindowMaximized { get; set; } = false;

        [JsonPropertyName("scenery_splitter_width")]
        public double ScenerySplitterWidth { get; set; } = 340;

        [JsonPropertyName("theme")]
        public string Theme { get; set; } = "dark";

        [JsonPropertyName("window_geometry")]
        public string WindowGeometry { get; set; } = "1200x800";

        [JsonPropertyName("window_left")]
        public double? WindowLeft { get; set; }

        [JsonPropertyName("window_top")]
        public double? WindowTop { get; set; }

        [JsonPropertyName("window_width")]
        public double WindowWidth { get; set; } = 1240;

        [JsonPropertyName("window_height")]
        public double WindowHeight { get; set; } = 800;

        [JsonPropertyName("window_maximized")]
        public bool WindowMaximized { get; set; } = false;

        [JsonPropertyName("try_default_password")]
        public bool TryDefaultPassword { get; set; } = false;

        [JsonPropertyName("password_source")]
        public string PasswordSource { get; set; } = "Default";

        [JsonPropertyName("default_password")]
        public string DefaultPassword { get; set; } = string.Empty;

        [JsonPropertyName("last_used_password")]
        public string LastUsedPassword { get; set; } = string.Empty;

        [JsonPropertyName("delete_archives_after_extraction")]
        public bool DeleteArchivesAfterExtraction { get; set; } = true;

        [JsonPropertyName("include_companion_files")]
        public bool IncludeCompanionFiles { get; set; } = true;

        [JsonPropertyName("use_recycle_bin")]
        public bool UseRecycleBin { get; set; } = true;

        /// <summary>
        /// Controls whether Scenery folders include State/Region subfolders under Country:
        /// "All" (default), "SelectedOnly" (only countries listed in SceneryRegionCountries), or "None" (Country only).
        /// </summary>
        [JsonPropertyName("scenery_region_mode")]
        public string SceneryRegionMode { get; set; } = "All";

        /// <summary>
        /// Comma-separated ISO-2 country codes or country names that use Country/State subfolders when SceneryRegionMode == "SelectedOnly".
        /// </summary>
        [JsonPropertyName("scenery_region_countries")]
        public string SceneryRegionCountries { get; set; } = "US, CA, AU, BR, DE, GB, FR";

        public static (List<string> ValidCodes, List<string> InvalidTokens) ValidateCountryEntries(
            string? rawEntries,
            IReadOnlyDictionary<string, Models.Country>? knownCountries)
        {
            var validCodes = new List<string>();
            var invalidTokens = new List<string>();
            if (string.IsNullOrWhiteSpace(rawEntries))
                return (validCodes, invalidTokens);

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var tokens = rawEntries.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);

            foreach (var raw in tokens)
            {
                var token = raw.Trim();
                if (token.Length == 0) continue;

                // Common informal alias: UK -> GB
                string lookup = string.Equals(token, "UK", StringComparison.OrdinalIgnoreCase) ? "GB" : token;

                if (knownCountries != null && knownCountries.Count > 0)
                {
                    Models.Country? matched = null;
                    if (knownCountries.TryGetValue(lookup.ToUpperInvariant(), out var byCode))
                    {
                        matched = byCode;
                    }
                    else
                    {
                        matched = knownCountries.Values.FirstOrDefault(c =>
                            string.Equals(c.Code, lookup, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(c.Name, lookup, StringComparison.OrdinalIgnoreCase));
                    }

                    if (matched != null)
                    {
                        var normCode = matched.Code.ToUpperInvariant();
                        if (seen.Add(normCode)) validCodes.Add(normCode);
                    }
                    else
                    {
                        invalidTokens.Add(token);
                    }
                }
                else
                {
                    // Fallback validation when country DB hasn't loaded yet: expect 2-letter ISO code or alphabetic name
                    if (lookup.Length == 2 && lookup.All(char.IsLetter))
                    {
                        var normCode = lookup.ToUpperInvariant();
                        if (seen.Add(normCode)) validCodes.Add(normCode);
                    }
                    else
                    {
                        invalidTokens.Add(token);
                    }
                }
            }

            return (validCodes, invalidTokens);
        }

        public bool ShouldUseRegionSubfolder(string? countryCode, string? countryName = null)
        {
            var mode = SceneryRegionMode?.Trim() ?? "All";
            if (string.Equals(mode, "None", StringComparison.OrdinalIgnoreCase))
                return false;

            if (string.Equals(mode, "SelectedOnly", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(SceneryRegionCountries))
                    return false;

                var tokens = SceneryRegionCountries.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var raw in tokens)
                {
                    var token = raw.Trim();
                    if (token.Length == 0) continue;
                    if (string.Equals(token, "UK", StringComparison.OrdinalIgnoreCase)) token = "GB";

                    if (!string.IsNullOrWhiteSpace(countryCode) &&
                        string.Equals(token, countryCode.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                    if (!string.IsNullOrWhiteSpace(countryName) &&
                        string.Equals(token, countryName.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
                return false;
            }

            return true;
        }
    }

    public class SettingsManager
    {
        private const string DpapiPrefix = "dpapi:";

        public static readonly string LEGACY_CONFIG_DIR = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".msfs_mod_organizer"
        );
        public static readonly string DEFAULT_CONFIG_DIR = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".hangarsort"
        );
        public static readonly string DEFAULT_CONFIG_FILE = Path.Combine(DEFAULT_CONFIG_DIR, "settings_v3.json");

        private static bool _legacyMigrationChecked;

        private readonly string _configFile;
        private readonly string _configDir;
        private readonly IFileSystem _fileSystem;

        public AppSettings Current { get; private set; }

        public SettingsManager(string? configPath = null, IFileSystem? fileSystem = null)
        {
            _fileSystem = fileSystem ?? new FileSystem();
            if (configPath == null && !_legacyMigrationChecked)
            {
                _legacyMigrationChecked = true;
                MigrateLegacyDirectoryIfNeeded(LEGACY_CONFIG_DIR, DEFAULT_CONFIG_DIR, _fileSystem);
            }

            _configFile = configPath ?? DEFAULT_CONFIG_FILE;
            _configDir = _fileSystem.Path.GetDirectoryName(_configFile) ?? DEFAULT_CONFIG_DIR;
            Current = new AppSettings();
            Load();
        }

        /// <summary>
        /// Seamlessly copies settings, presets, overrides, history, and caches from the legacy
        /// %USERPROFILE%\.msfs_mod_organizer folder into %USERPROFILE%\.hangarsort on first launch.
        /// </summary>
        public static bool MigrateLegacyDirectoryIfNeeded(string legacyDir, string newDir, IFileSystem? fileSystem = null)
        {
            var fs = fileSystem ?? new FileSystem();
            try
            {
                if (!fs.Directory.Exists(legacyDir))
                    return false;

                var newSettingsFile = fs.Path.Combine(newDir, "settings_v3.json");
                if (fs.File.Exists(newSettingsFile))
                    return false;

                fs.Directory.CreateDirectory(newDir);
                CopyDirectoryMissingFiles(legacyDir, newDir, fs);
                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Legacy settings migration skipped: {ex.Message}");
                return false;
            }
        }

        private static void CopyDirectoryMissingFiles(string sourceDir, string destDir, IFileSystem fs)
        {
            fs.Directory.CreateDirectory(destDir);
            foreach (var file in fs.Directory.GetFiles(sourceDir))
            {
                var destFile = fs.Path.Combine(destDir, fs.Path.GetFileName(file));
                if (!fs.File.Exists(destFile))
                {
                    fs.File.Copy(file, destFile, overwrite: false);
                }
            }
            foreach (var subDir in fs.Directory.GetDirectories(sourceDir))
            {
                var destSub = fs.Path.Combine(destDir, fs.Path.GetFileName(subDir));
                CopyDirectoryMissingFiles(subDir, destSub, fs);
            }
        }

        public void Load()
        {
            try
            {
                if (_fileSystem.File.Exists(_configFile))
                {
                    string json = _fileSystem.File.ReadAllText(_configFile);
                    Current = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
                    Current.DefaultPassword = UnprotectString(Current.DefaultPassword);
                    Current.LastUsedPassword = UnprotectString(Current.LastUsedPassword);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error loading settings: {ex.Message}");
            }
        }

        public void Save()
        {
            try
            {
                if (!_fileSystem.Directory.Exists(_configDir))
                {
                    _fileSystem.Directory.CreateDirectory(_configDir);
                }

                // Temporarily protect sensitive fields when serializing to disk while keeping plaintext in memory
                string plainDefault = Current.DefaultPassword;
                string plainLastUsed = Current.LastUsedPassword;

                try
                {
                    Current.DefaultPassword = ProtectString(plainDefault);
                    Current.LastUsedPassword = ProtectString(plainLastUsed);

                    string json = JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true });
                    _fileSystem.File.WriteAllText(_configFile, json);
                }
                finally
                {
                    Current.DefaultPassword = plainDefault;
                    Current.LastUsedPassword = plainLastUsed;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error saving settings: {ex.Message}");
            }
        }

        public static string ProtectString(string? plainText)
        {
            if (string.IsNullOrEmpty(plainText)) return string.Empty;
            if (plainText.StartsWith(DpapiPrefix, StringComparison.Ordinal)) return plainText;

            try
            {
                byte[] bytes = Encoding.UTF8.GetBytes(plainText);
                byte[] encrypted = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
                return DpapiPrefix + Convert.ToBase64String(encrypted);
            }
            catch
            {
                return plainText;
            }
        }

        public static string UnprotectString(string? storedValue)
        {
            if (string.IsNullOrEmpty(storedValue)) return string.Empty;
            if (!storedValue.StartsWith(DpapiPrefix, StringComparison.Ordinal)) return storedValue;

            try
            {
                byte[] encrypted = Convert.FromBase64String(storedValue.Substring(DpapiPrefix.Length));
                byte[] decrypted = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(decrypted);
            }
            catch
            {
                return string.Empty;
            }
        }
    }
}
