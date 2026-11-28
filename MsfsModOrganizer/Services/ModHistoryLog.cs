using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text.Json;

namespace MsfsModOrganizer.Services
{
    public class ModHistoryEntry
    {
        public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
        public string Action { get; set; } = string.Empty; // Install, Update, Replace, Uninstall, Undo
        public string ModName { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string VersionInfo { get; set; } = string.Empty;
        public string Icao { get; set; } = string.Empty;
        public string TargetPath { get; set; } = string.Empty;

        public string FormattedTimestamp => TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    }

    /// <summary>
    /// Persistent history log of addon installs, updates, replacements, undos, and uninstalls
    /// so users can easily audit recent changes (e.g. when troubleshooting MSFS CTDs).
    /// </summary>
    public class ModHistoryLog
    {
        private const int MaxEntries = 1000;

        public static readonly string DEFAULT_HISTORY_FILE = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".msfs_mod_organizer", "mod_history_v3.json");

        private readonly IFileSystem _fileSystem;
        private readonly string _historyFilePath;
        private readonly object _sync = new();

        public ModHistoryLog(IFileSystem? fileSystem = null, string? historyFilePath = null)
        {
            _fileSystem = fileSystem ?? new FileSystem();
            _historyFilePath = historyFilePath ?? DEFAULT_HISTORY_FILE;
        }

        public List<ModHistoryEntry> GetEntries()
        {
            lock (_sync)
            {
                return LoadInternal()
                    .OrderByDescending(e => e.TimestampUtc)
                    .ToList();
            }
        }

        public void Record(ModHistoryEntry entry)
        {
            RecordBatch(new[] { entry });
        }

        public void RecordBatch(IEnumerable<ModHistoryEntry> newEntries)
        {
            var batch = newEntries?.ToList();
            if (batch == null || batch.Count == 0) return;

            lock (_sync)
            {
                var all = LoadInternal();
                all.InsertRange(0, batch);
                if (all.Count > MaxEntries)
                {
                    all = all
                        .OrderByDescending(e => e.TimestampUtc)
                        .Take(MaxEntries)
                        .ToList();
                }
                SaveInternal(all);
            }
        }

        public void Clear()
        {
            lock (_sync)
            {
                SaveInternal(new List<ModHistoryEntry>());
            }
        }

        private List<ModHistoryEntry> LoadInternal()
        {
            try
            {
                if (_fileSystem.File.Exists(_historyFilePath))
                {
                    var json = _fileSystem.File.ReadAllText(_historyFilePath);
                    return JsonSerializer.Deserialize<List<ModHistoryEntry>>(json) ?? new List<ModHistoryEntry>();
                }
            }
            catch
            {
                // Ignore corrupt history file
            }
            return new List<ModHistoryEntry>();
        }

        private void SaveInternal(List<ModHistoryEntry> entries)
        {
            try
            {
                var dir = _fileSystem.Path.GetDirectoryName(_historyFilePath);
                if (!string.IsNullOrEmpty(dir) && !_fileSystem.Directory.Exists(dir))
                {
                    _fileSystem.Directory.CreateDirectory(dir);
                }

                var json = JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true });
                _fileSystem.File.WriteAllText(_historyFilePath, json);
            }
            catch
            {
                // Non-fatal if history write fails
            }
        }
    }
}
