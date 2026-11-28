using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using MsfsModOrganizer.Models;

namespace MsfsModOrganizer.Services
{
    public class ModScanner
    {
        private readonly IFileSystem _fileSystem;

        public ModScanner(IFileSystem? fileSystem = null)
        {
            _fileSystem = fileSystem ?? new FileSystem();
        }

        public (List<Mod> Mods, List<string> ArchivesFound) FindMods(string rootPath, int maxDepth = 5, Action<string>? logCallback = null)
        {
            var mods = new List<Mod>();
            var archivesFound = new List<string>();

            void ScanDirectory(string path, int depth)
            {
                if (depth > maxDepth) return;

                try
                {
                    var manifestPath = _fileSystem.Path.Combine(path, "manifest.json");
                    if (_fileSystem.File.Exists(manifestPath))
                    {
                        var dirName = _fileSystem.DirectoryInfo.New(path).Name;
                        var mod = new Mod { Path = path, Name = dirName };
                        mod.LoadMetadata(_fileSystem); // load to get content type, etc
                        mods.Add(mod);
                        return; // don't scan deeper once mod is found
                    }

                    var dirInfo = _fileSystem.DirectoryInfo.New(path);
                    foreach (var info in dirInfo.GetFileSystemInfos())
                    {
                        if (info.Name.StartsWith('.')) continue;

                        if (info is IFileInfo fi)
                        {
                            if (ArchiveExtractor.IsArchive(fi.FullName))
                            {
                                archivesFound.Add(fi.FullName);
                            }
                        }
                        else if (info is IDirectoryInfo di)
                        {
                            ScanDirectory(di.FullName, depth + 1);
                        }
                    }
                }
                catch (UnauthorizedAccessException)
                {
                    logCallback?.Invoke($"  Permission denied: {path}");
                }
                catch (Exception ex)
                {
                    logCallback?.Invoke($"  Error scanning {path}: {ex.Message}");
                }
            }

            if (_fileSystem.Directory.Exists(rootPath))
            {
                ScanDirectory(rootPath, 0);
            }

            logCallback?.Invoke($"Found {mods.Count} mods with manifest.json");
            if (archivesFound.Count > 0)
            {
                logCallback?.Invoke($"Found {archivesFound.Count} archives that might need extraction");
            }

            return (mods, archivesFound);
        }
    }
}

