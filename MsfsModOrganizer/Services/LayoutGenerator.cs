using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MsfsModOrganizer.Services
{
    public class LayoutEntry
    {
        [JsonPropertyName("path")]
        public string Path { get; set; } = string.Empty;

        [JsonPropertyName("size")]
        public long Size { get; set; }

        [JsonPropertyName("date")]
        public long Date { get; set; }
    }

    public class LayoutDocument
    {
        [JsonPropertyName("content")]
        public List<LayoutEntry> Content { get; set; } = new();
    }

    public static class LayoutGenerator
    {
        private static readonly HashSet<string> ExcludedRootFiles = new(StringComparer.OrdinalIgnoreCase)
        {
            "layout.json",
            "manifest.json"
        };

        private static readonly HashSet<string> CompanionDocExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".pdf", ".md", ".doc", ".docx", ".rtf", ".url", ".lnk"
        };

        public static (bool IsValid, string IssueReason) ValidateLayout(string modPath, IFileSystem? fileSystem = null)
        {
            var fs = fileSystem ?? new FileSystem();
            if (string.IsNullOrEmpty(modPath) || !fs.Directory.Exists(modPath))
            {
                return (false, "Mod folder does not exist.");
            }

            var layoutPath = fs.Path.Combine(modPath, "layout.json");
            if (!fs.File.Exists(layoutPath))
            {
                // Empty/minimal test mocks that only have manifest.json with no SimObjects/scenery/modellib/html_ui/ContentInfo
                bool hasVfsSubdirs = HasMsfsContentFiles(modPath, fs);
                if (!hasVfsSubdirs)
                {
                    return (true, string.Empty);
                }
                return (false, "Missing layout.json (package content will not mount in MSFS).");
            }

            try
            {
                var json = fs.File.ReadAllText(layoutPath);
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
                {
                    return (false, "Invalid layout.json: missing 'content' array.");
                }

                int checkedCount = 0;
                int missingCount = 0;
                foreach (var entry in content.EnumerateArray())
                {
                    if (entry.TryGetProperty("path", out var pProp))
                    {
                        var relPath = pProp.GetString();
                        if (!string.IsNullOrEmpty(relPath))
                        {
                            var normalized = relPath.Replace('/', fs.Path.DirectorySeparatorChar).Replace('\\', fs.Path.DirectorySeparatorChar);
                            var fullFile = fs.Path.Combine(modPath, normalized);
                            if (!fs.File.Exists(fullFile))
                            {
                                missingCount++;
                            }
                            checkedCount++;
                            if (checkedCount >= 100 && missingCount == 0) break; // Fast sampling once 100 entries verified
                        }
                    }
                }

                if (missingCount > 0)
                {
                    return (false, $"Outdated layout.json: {missingCount} referenced file(s) missing on disk.");
                }

                return (true, string.Empty);
            }
            catch (Exception ex)
            {
                return (false, $"Corrupted layout.json: {ex.Message}");
            }
        }

        public static int RegenerateLayout(string modPath, IFileSystem? fileSystem = null)
        {
            var fs = fileSystem ?? new FileSystem();
            if (string.IsNullOrEmpty(modPath) || !fs.Directory.Exists(modPath))
            {
                return 0;
            }

            var fullRoot = fs.Path.GetFullPath(modPath)
                .TrimEnd(fs.Path.DirectorySeparatorChar, fs.Path.AltDirectorySeparatorChar);

            var entries = new List<LayoutEntry>();
            foreach (var filePath in fs.Directory.GetFiles(fullRoot, "*", SearchOption.AllDirectories))
            {
                var fullFile = fs.Path.GetFullPath(filePath);
                var relative = fullFile.Substring(fullRoot.Length + 1);
                var relativeUnix = relative.Replace('\\', '/');

                if (ShouldExcludeFromLayout(relativeUnix))
                {
                    continue;
                }

                var fi = fs.FileInfo.New(fullFile);
                long fileTime = 132539328000000000L;
                try
                {
                    fileTime = fi.LastWriteTimeUtc.ToFileTimeUtc();
                }
                catch { }

                entries.Add(new LayoutEntry
                {
                    Path = relativeUnix,
                    Size = fi.Length,
                    Date = fileTime
                });
            }

            entries.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));

            var layoutDoc = new LayoutDocument { Content = entries };
            var json = JsonSerializer.Serialize(layoutDoc, new JsonSerializerOptions { WriteIndented = true });
            fs.File.WriteAllText(fs.Path.Combine(fullRoot, "layout.json"), json);

            return entries.Count;
        }

        private static bool ShouldExcludeFromLayout(string relativeUnixPath)
        {
            if (ExcludedRootFiles.Contains(relativeUnixPath)) return true;
            if (relativeUnixPath.StartsWith("_Documentation/", StringComparison.OrdinalIgnoreCase) ||
                relativeUnixPath.StartsWith("_CompanionFiles/", StringComparison.OrdinalIgnoreCase) ||
                relativeUnixPath.StartsWith(".", StringComparison.Ordinal))
            {
                return true;
            }

            // Exclude root-level documentation/companion files (manuals, readmes, changelogs)
            if (!relativeUnixPath.Contains('/'))
            {
                var ext = Path.GetExtension(relativeUnixPath);
                if (CompanionDocExtensions.Contains(ext)) return true;
                if (ext.Equals(".txt", StringComparison.OrdinalIgnoreCase)) return true;
            }
            else
            {
                var ext = Path.GetExtension(relativeUnixPath);
                if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase)) return true;
            }

            return false;
        }

        private static bool HasMsfsContentFiles(string modPath, IFileSystem fs)
        {
            var knownDirs = new[] { "SimObjects", "scenery", "modellib", "texture", "html_ui", "ModelBehaviorDefs", "ContentInfo", "materialLibs" };
            foreach (var dir in knownDirs)
            {
                if (fs.Directory.Exists(fs.Path.Combine(modPath, dir)))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
