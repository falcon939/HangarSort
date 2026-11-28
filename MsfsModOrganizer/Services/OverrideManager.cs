using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Text.Json;

namespace MsfsModOrganizer.Services
{
    public class OverrideManager
    {
        public static readonly string DEFAULT_OVERRIDES_FILE = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".msfs_mod_organizer", "mod_overrides.json");

        private readonly string _overridesFilePath;
        private readonly IFileSystem _fileSystem;
        private Dictionary<string, Dictionary<string, object>> _overrides = new();

        public Dictionary<string, Dictionary<string, object>> AllOverrides => _overrides;

        public OverrideManager(string? overridesFilePath = null, IFileSystem? fileSystem = null)
        {
            _fileSystem = fileSystem ?? new FileSystem();
            _overridesFilePath = overridesFilePath ?? DEFAULT_OVERRIDES_FILE;
            Load();
        }

        public void Load()
        {
            if (_fileSystem.File.Exists(_overridesFilePath))
            {
                try
                {
                    var json = _fileSystem.File.ReadAllText(_overridesFilePath);
                    _overrides = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, object>>>(json) ?? new();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error loading overrides: {ex.Message}");
                    _overrides = new();
                }
            }
        }

        public void Save()
        {
            try
            {
                var dirPath = _fileSystem.Path.GetDirectoryName(_overridesFilePath);
                if (!string.IsNullOrEmpty(dirPath) && !_fileSystem.Directory.Exists(dirPath))
                {
                    _fileSystem.Directory.CreateDirectory(dirPath);
                }
                var json = JsonSerializer.Serialize(_overrides, new JsonSerializerOptions { WriteIndented = true });
                _fileSystem.File.WriteAllText(_overridesFilePath, json);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error saving overrides: {ex.Message}");
            }
        }

        public string? GetOverride(string modName, string key)
        {
            if (_overrides.TryGetValue(modName, out var modOverrides))
            {
                if (modOverrides.TryGetValue(key, out var val))
                {
                    return val?.ToString();
                }
            }
            return null;
        }

        public void SetOverride(string modName, string key, string? value, bool autoSave = true)
        {
            if (!_overrides.ContainsKey(modName))
            {
                _overrides[modName] = new Dictionary<string, object>();
            }

            if (value == null)
            {
                _overrides[modName].Remove(key);
                if (_overrides[modName].Count == 0)
                {
                    _overrides.Remove(modName);
                }
            }
            else
            {
                _overrides[modName][key] = value;
            }

            if (autoSave)
            {
                Save();
            }
        }
    }
}
