using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using MsfsModOrganizer.Models;

namespace MsfsModOrganizer.Services
{
    public sealed class CommunityFolderOption
    {
        public string SimLabel { get; init; } = string.Empty;
        public string CommunityPath { get; init; } = string.Empty;
    }

    public sealed class LinkerPreset
    {
        public string Name { get; set; } = string.Empty;
        public List<string> ModNames { get; set; } = new();
    }

    /// <summary>
    /// Native MSFS Addons Linker engine using Windows NTFS Directory Junctions (no Administrator or Developer Mode required).
    /// Fully compatible with existing MSFS Addons Linker junctions, while protecting real (non-link) Community packages.
    /// </summary>
    public class CommunityLinker
    {
        public static readonly string DEFAULT_PRESETS_FILE = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".msfs_mod_organizer", "linker_presets_v1.json");

        private readonly IFileSystem _fileSystem;
        private readonly string _presetsFilePath;
        // Used only when _fileSystem is MockFileSystem in unit tests (since MockFileSystem does not emulate Win32 IOCTLs)
        private readonly Dictionary<string, string> _mockJunctions = new(StringComparer.OrdinalIgnoreCase);

        public CommunityLinker(IFileSystem? fileSystem = null, string? presetsFilePath = null)
        {
            _fileSystem = fileSystem ?? new FileSystem();
            _presetsFilePath = presetsFilePath ?? DEFAULT_PRESETS_FILE;
        }

        private bool IsRealFileSystem => _fileSystem is FileSystem;

        /// <summary>
        /// Auto-detects MSFS 2024 and MSFS 2020 Community folders by parsing InstalledPackagesPath from UserCfg.opt.
        /// </summary>
        public static List<CommunityFolderOption> DetectCommunityFolders(
            IFileSystem? fileSystem = null,
            string? localAppDataOverride = null,
            string? appDataOverride = null)
        {
            var fs = fileSystem ?? new FileSystem();
            var options = new List<CommunityFolderOption>();

            string localAppData = localAppDataOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string appData = appDataOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

            var candidates = new List<(string SimLabel, string UserCfgPath, bool Is2024)>();

            if (!string.IsNullOrWhiteSpace(localAppData))
            {
                candidates.Add(("MSFS 2024 (MS Store)", fs.Path.Combine(localAppData, "Packages", MsfsLauncher.Msfs2024StorePackage, "LocalCache", "UserCfg.opt"), true));
                candidates.Add(("MSFS 2020 (MS Store)", fs.Path.Combine(localAppData, "Packages", MsfsLauncher.Msfs2020StorePackage, "LocalCache", "UserCfg.opt"), false));
            }

            if (!string.IsNullOrWhiteSpace(appData))
            {
                candidates.Add(("MSFS 2024 (Steam)", fs.Path.Combine(appData, "Microsoft Flight Simulator 2024", "UserCfg.opt"), true));
                candidates.Add(("MSFS 2020 (Steam)", fs.Path.Combine(appData, "Microsoft Flight Simulator", "UserCfg.opt"), false));
            }

            foreach (var (label, cfgPath, is2024) in candidates)
            {
                var packagesRoot = ParseInstalledPackagesPath(fs, cfgPath);
                if (string.IsNullOrWhiteSpace(packagesRoot)) continue;

                // MSFS 2024 uses Community inside InstalledPackagesPath (or occasionally Community2024 alongside shared roots)
                string primaryCommunity = fs.Path.Combine(packagesRoot, "Community");
                string alt2024Community = fs.Path.Combine(packagesRoot, "Community2024");

                string? resolved = null;
                if (is2024 && fs.Directory.Exists(alt2024Community) && !fs.Directory.Exists(primaryCommunity))
                {
                    resolved = alt2024Community;
                }
                else if (fs.Directory.Exists(primaryCommunity))
                {
                    resolved = primaryCommunity;
                }
                else if (fs.Directory.Exists(packagesRoot))
                {
                    resolved = primaryCommunity;
                }

                if (!string.IsNullOrWhiteSpace(resolved) &&
                    !options.Any(o => string.Equals(NormalizePath(fs, o.CommunityPath), NormalizePath(fs, resolved), StringComparison.OrdinalIgnoreCase)))
                {
                    options.Add(new CommunityFolderOption
                    {
                        SimLabel = label,
                        CommunityPath = resolved
                    });
                }
            }

            return options;
        }

        public static string? ParseInstalledPackagesPath(IFileSystem fs, string userCfgPath)
        {
            if (string.IsNullOrWhiteSpace(userCfgPath) || !fs.File.Exists(userCfgPath))
                return null;

            try
            {
                string? found = null;
                foreach (var rawLine in fs.File.ReadAllLines(userCfgPath))
                {
                    var line = rawLine.Trim();
                    if (line.StartsWith("InstalledPackagesPath ", StringComparison.OrdinalIgnoreCase) ||
                        line.StartsWith("InstalledPackagesPath\t", StringComparison.OrdinalIgnoreCase))
                    {
                        int firstQuote = line.IndexOf('"');
                        int lastQuote = line.LastIndexOf('"');
                        if (firstQuote >= 0 && lastQuote > firstQuote)
                        {
                            found = line.Substring(firstQuote + 1, lastQuote - firstQuote - 1).Trim();
                        }
                    }
                }
                return found;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Scans the Community folder once and updates IsLinked on every installed mod in O(N) time.
        /// Recognizes junctions created by both HangarSort and MSFS Addons Linker.
        /// </summary>
        public void RefreshLinkStates(IEnumerable<Mod> installedMods, string? communityPath)
        {
            var mods = installedMods.ToList();
            if (string.IsNullOrWhiteSpace(communityPath) || !_fileSystem.Directory.Exists(communityPath))
            {
                foreach (var m in mods) m.IsLinked = false;
                return;
            }

            var linkedTargetPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var linkedFolderNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var subDir in SafeGetSubdirectories(communityPath))
            {
                var target = TryGetLinkTarget(subDir);
                if (!string.IsNullOrWhiteSpace(target))
                {
                    var normTarget = NormalizePath(_fileSystem, target);
                    linkedTargetPaths.Add(normTarget);
                    var linkName = _fileSystem.Path.GetFileName(subDir.TrimEnd('\\', '/'));
                    linkedFolderNames[linkName] = normTarget;
                }
            }

            foreach (var mod in mods)
            {
                if (string.IsNullOrWhiteSpace(mod.Path))
                {
                    mod.IsLinked = false;
                    continue;
                }

                var normModPath = NormalizePath(_fileSystem, mod.Path);
                mod.IsLinked = linkedTargetPaths.Contains(normModPath);
            }
        }

        /// <summary>
        /// Creates an NTFS Directory Junction in Community\&lt;ModFolderName&gt; -&gt; mod.Path.
        /// Never overwrites a real (non-link) folder in Community.
        /// </summary>
        public (bool Success, string Message) LinkMod(Mod mod, string? communityPath)
        {
            if (string.IsNullOrWhiteSpace(communityPath))
                return (false, "Configure your MSFS Community folder in Settings first.");

            if (string.IsNullOrWhiteSpace(mod.Path) || !_fileSystem.Directory.Exists(mod.Path))
                return (false, $"Addon folder does not exist: {mod.Path}");

            try
            {
                if (!_fileSystem.Directory.Exists(communityPath))
                {
                    _fileSystem.Directory.CreateDirectory(communityPath);
                }

                string folderName = _fileSystem.DirectoryInfo.New(mod.Path).Name;
                string linkPath = _fileSystem.Path.Combine(communityPath, folderName);
                string fullTarget = NormalizePath(_fileSystem, mod.Path);

                if (LinkOrDirectoryExists(linkPath))
                {
                    var existingTarget = TryGetLinkTarget(linkPath);
                    if (existingTarget == null)
                    {
                        // Real non-link folder installed directly in Community (e.g. Fenix / Navigraph / GSX) — NEVER overwrite!
                        return (false, $"Skipped '{mod.Name}': a real (non-linked) folder with the same name already exists in Community.");
                    }

                    if (string.Equals(NormalizePath(_fileSystem, existingTarget), fullTarget, StringComparison.OrdinalIgnoreCase))
                    {
                        mod.IsLinked = true;
                        return (true, $"'{mod.Name}' is already linked.");
                    }

                    // Existing junction points to an outdated location (e.g. old version path) -> replace the junction cleanly
                    DeleteJunctionOnly(linkPath);
                }

                CreateDirectoryJunction(linkPath, fullTarget);
                mod.IsLinked = true;
                return (true, $"Linked '{mod.Name}' into Community.");
            }
            catch (Exception ex)
            {
                return (false, $"Failed to link '{mod.Name}': {ex.Message}");
            }
        }

        /// <summary>
        /// Removes the junction in Community pointing to mod.Path (without touching mod.Path or any real Community folder).
        /// </summary>
        public (bool Success, string Message) UnlinkMod(Mod mod, string? communityPath)
        {
            if (string.IsNullOrWhiteSpace(communityPath) || !_fileSystem.Directory.Exists(communityPath))
            {
                mod.IsLinked = false;
                return (true, "Community folder not present.");
            }

            try
            {
                string normModPath = !string.IsNullOrWhiteSpace(mod.Path) ? NormalizePath(_fileSystem, mod.Path) : string.Empty;
                string directLinkPath = _fileSystem.Path.Combine(communityPath, mod.Name);
                int removed = 0;

                // 1. Fast path: Community\<mod.Name>
                if (LinkOrDirectoryExists(directLinkPath))
                {
                    var target = TryGetLinkTarget(directLinkPath);
                    if (target != null &&
                        (string.IsNullOrEmpty(normModPath) ||
                         string.Equals(NormalizePath(_fileSystem, target), normModPath, StringComparison.OrdinalIgnoreCase) ||
                         !_fileSystem.Directory.Exists(target)))
                    {
                        DeleteJunctionOnly(directLinkPath);
                        removed++;
                    }
                }

                // 2. Also check any renamed junction in Community pointing to the exact mod.Path
                if (!string.IsNullOrEmpty(normModPath))
                {
                    foreach (var subDir in SafeGetSubdirectories(communityPath))
                    {
                        var target = TryGetLinkTarget(subDir);
                        if (target != null && string.Equals(NormalizePath(_fileSystem, target), normModPath, StringComparison.OrdinalIgnoreCase))
                        {
                            DeleteJunctionOnly(subDir);
                            removed++;
                        }
                    }
                }

                mod.IsLinked = false;
                return (true, removed > 0 ? $"Unlinked '{mod.Name}' from Community." : $"'{mod.Name}' was not linked.");
            }
            catch (Exception ex)
            {
                return (false, $"Failed to unlink '{mod.Name}': {ex.Message}");
            }
        }

        /// <summary>
        /// Removes broken/dangling junctions in Community whose target directory no longer exists on disk.
        /// Real (non-reparse-point) Community folders are never touched.
        /// </summary>
        public int CleanBrokenLinks(string? communityPath)
        {
            if (string.IsNullOrWhiteSpace(communityPath) || !_fileSystem.Directory.Exists(communityPath))
                return 0;

            int cleaned = 0;
            foreach (var subDir in SafeGetSubdirectories(communityPath))
            {
                var target = TryGetLinkTarget(subDir);
                if (target != null && !_fileSystem.Directory.Exists(target))
                {
                    try
                    {
                        DeleteJunctionOnly(subDir);
                        cleaned++;
                    }
                    catch { }
                }
            }
            return cleaned;
        }

        #region Presets

        public List<LinkerPreset> GetPresets()
        {
            try
            {
                if (_fileSystem.File.Exists(_presetsFilePath))
                {
                    var json = _fileSystem.File.ReadAllText(_presetsFilePath);
                    return (JsonSerializer.Deserialize<List<LinkerPreset>>(json) ?? new List<LinkerPreset>())
                        .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                }
            }
            catch { }
            return new List<LinkerPreset>();
        }

        public void SavePreset(string name, IEnumerable<string> linkedModNames)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            var trimmed = name.Trim();
            var all = GetPresets();
            all.RemoveAll(p => string.Equals(p.Name, trimmed, StringComparison.OrdinalIgnoreCase));
            all.Add(new LinkerPreset
            {
                Name = trimmed,
                ModNames = linkedModNames
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                    .ToList()
            });
            SavePresetsInternal(all);
        }

        public void DeletePreset(string name)
        {
            var all = GetPresets();
            if (all.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) > 0)
            {
                SavePresetsInternal(all);
            }
        }

        public (int Linked, int Unlinked, int Errors) ApplyPreset(
            LinkerPreset preset,
            IEnumerable<Mod> allInstalledMods,
            string? communityPath)
        {
            var wanted = new HashSet<string>(preset.ModNames, StringComparer.OrdinalIgnoreCase);
            int linked = 0, unlinked = 0, errors = 0;

            foreach (var mod in allInstalledMods)
            {
                bool shouldLink = wanted.Contains(mod.Name);
                if (shouldLink && !mod.IsLinked)
                {
                    var (ok, _) = LinkMod(mod, communityPath);
                    if (ok) linked++; else errors++;
                }
                else if (!shouldLink && mod.IsLinked)
                {
                    var (ok, _) = UnlinkMod(mod, communityPath);
                    if (ok) unlinked++; else errors++;
                }
            }

            CleanBrokenLinks(communityPath);
            return (linked, unlinked, errors);
        }

        private void SavePresetsInternal(List<LinkerPreset> presets)
        {
            try
            {
                var dir = _fileSystem.Path.GetDirectoryName(_presetsFilePath);
                if (!string.IsNullOrEmpty(dir) && !_fileSystem.Directory.Exists(dir))
                {
                    _fileSystem.Directory.CreateDirectory(dir);
                }
                var json = JsonSerializer.Serialize(
                    presets.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList(),
                    new JsonSerializerOptions { WriteIndented = true });
                _fileSystem.File.WriteAllText(_presetsFilePath, json);
            }
            catch { }
        }

        #endregion

        #region Low-Level NTFS Directory Junction Implementation

        public string? TryGetLinkTarget(string directoryPath)
        {
            var norm = NormalizePath(_fileSystem, directoryPath);
            if (!IsRealFileSystem)
            {
                return _mockJunctions.TryGetValue(norm, out var mockTarget) ? mockTarget : null;
            }

            try
            {
                var di = new DirectoryInfo(directoryPath);
                if ((di.Attributes & FileAttributes.ReparsePoint) == 0)
                    return null;

                var target = di.LinkTarget;
                if (string.IsNullOrWhiteSpace(target)) return null;

                if (target.StartsWith(@"\??\", StringComparison.Ordinal))
                    target = target.Substring(4);

                return Path.IsPathRooted(target)
                    ? target
                    : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(directoryPath) ?? string.Empty, target));
            }
            catch
            {
                return null;
            }
        }

        private bool LinkOrDirectoryExists(string path)
        {
            var norm = NormalizePath(_fileSystem, path);
            if (!IsRealFileSystem)
            {
                return _mockJunctions.ContainsKey(norm) || _fileSystem.Directory.Exists(path);
            }

            try
            {
                var di = new DirectoryInfo(path);
                return di.Exists || ((int)di.Attributes != -1 && (di.Attributes & FileAttributes.ReparsePoint) != 0);
            }
            catch
            {
                return false;
            }
        }

        private IEnumerable<string> SafeGetSubdirectories(string communityPath)
        {
            if (!IsRealFileSystem)
            {
                var realDirs = _fileSystem.Directory.Exists(communityPath)
                    ? _fileSystem.Directory.GetDirectories(communityPath)
                    : Array.Empty<string>();
                var normComm = NormalizePath(_fileSystem, communityPath);
                var mockDirs = _mockJunctions.Keys
                    .Where(k => string.Equals(NormalizePath(_fileSystem, _fileSystem.Path.GetDirectoryName(k) ?? ""), normComm, StringComparison.OrdinalIgnoreCase));
                return realDirs.Concat(mockDirs).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }

            try
            {
                return Directory.GetDirectories(communityPath);
            }
            catch
            {
                return Array.Empty<string>();
            }
        }

        private void DeleteJunctionOnly(string linkPath)
        {
            var norm = NormalizePath(_fileSystem, linkPath);
            if (!IsRealFileSystem)
            {
                if (!_mockJunctions.Remove(norm))
                    throw new InvalidOperationException($"Refusing to delete non-junction directory: {linkPath}");
                if (_fileSystem.Directory.Exists(linkPath))
                    _fileSystem.Directory.Delete(linkPath, recursive: false);
                return;
            }

            var di = new DirectoryInfo(linkPath);
            if ((di.Attributes & FileAttributes.ReparsePoint) == 0)
            {
                throw new InvalidOperationException($"Safety block: '{linkPath}' is not a junction/symlink.");
            }

            // Directory.Delete(..., recursive: false) on an NTFS junction removes ONLY the reparse point!
            Directory.Delete(linkPath, recursive: false);
        }

        public void CreateDirectoryJunction(string junctionPath, string targetPath)
        {
            string fullJunction = NormalizePath(_fileSystem, junctionPath);
            string fullTarget = NormalizePath(_fileSystem, targetPath);

            if (!IsRealFileSystem)
            {
                if (!_fileSystem.Directory.Exists(fullJunction))
                {
                    _fileSystem.Directory.CreateDirectory(fullJunction);
                }
                _mockJunctions[fullJunction] = fullTarget;
                return;
            }

            Directory.CreateDirectory(fullJunction);
            try
            {
                using SafeFileHandle handle = CreateFileW(
                    fullJunction,
                    GENERIC_WRITE,
                    FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                    IntPtr.Zero,
                    OPEN_EXISTING,
                    FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT,
                    IntPtr.Zero);

                if (handle.IsInvalid)
                {
                    Marshal.ThrowExceptionForHR(Marshal.GetHRForLastWin32Error());
                }

                string substituteName = @"\??\" + fullTarget;
                byte[] subBytes = Encoding.Unicode.GetBytes(substituteName);
                byte[] printBytes = Encoding.Unicode.GetBytes(fullTarget);

                int pathBufferLen = subBytes.Length + 2 + printBytes.Length + 2;
                int totalSize = 8 + 8 + pathBufferLen; // ReparseTag(4) + ReparseDataLength(2) + Reserved(2) + MountPointHeader(8) + PathBuffer

                byte[] buffer = new byte[totalSize];
                BitConverter.GetBytes(IO_REPARSE_TAG_MOUNT_POINT).CopyTo(buffer, 0);
                BitConverter.GetBytes((ushort)(8 + pathBufferLen)).CopyTo(buffer, 4);
                BitConverter.GetBytes((ushort)0).CopyTo(buffer, 6); // Reserved
                BitConverter.GetBytes((ushort)0).CopyTo(buffer, 8); // SubstituteNameOffset
                BitConverter.GetBytes((ushort)subBytes.Length).CopyTo(buffer, 10); // SubstituteNameLength
                BitConverter.GetBytes((ushort)(subBytes.Length + 2)).CopyTo(buffer, 12); // PrintNameOffset
                BitConverter.GetBytes((ushort)printBytes.Length).CopyTo(buffer, 14); // PrintNameLength

                Buffer.BlockCopy(subBytes, 0, buffer, 16, subBytes.Length);
                Buffer.BlockCopy(printBytes, 0, buffer, 16 + subBytes.Length + 2, printBytes.Length);

                bool ok = DeviceIoControl(
                    handle,
                    FSCTL_SET_REPARSE_POINT,
                    buffer,
                    buffer.Length,
                    IntPtr.Zero,
                    0,
                    out _,
                    IntPtr.Zero);

                if (!ok)
                {
                    int err = Marshal.GetHRForLastWin32Error();
                    Marshal.ThrowExceptionForHR(err);
                }
            }
            catch
            {
                try { Directory.Delete(fullJunction, recursive: false); } catch { }
                throw;
            }
        }

        private static string NormalizePath(IFileSystem fs, string path)
        {
            return fs.Path.GetFullPath(path)
                .TrimEnd(fs.Path.DirectorySeparatorChar, fs.Path.AltDirectorySeparatorChar);
        }

        private const uint GENERIC_WRITE = 0x40000000;
        private const uint FILE_SHARE_READ = 0x00000001;
        private const uint FILE_SHARE_WRITE = 0x00000002;
        private const uint FILE_SHARE_DELETE = 0x00000004;
        private const uint OPEN_EXISTING = 3;
        private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
        private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
        private const uint IO_REPARSE_TAG_MOUNT_POINT = 0xA0000003;
        private const uint FSCTL_SET_REPARSE_POINT = 0x000900A4;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(
            SafeFileHandle hDevice,
            uint dwIoControlCode,
            byte[] lpInBuffer,
            int nInBufferSize,
            IntPtr lpOutBuffer,
            int nOutBufferSize,
            out uint lpBytesReturned,
            IntPtr lpOverlapped);

        #endregion
    }
}
