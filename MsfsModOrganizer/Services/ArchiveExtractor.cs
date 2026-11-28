using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SevenZipExtractor;

namespace MsfsModOrganizer.Services
{
    public class ArchiveExtractor
    {
        private static readonly Regex PartRarRegex = new(@"\.part(\d+)\.rar$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex MultiVolume001Regex = new(@"\.(7z|zip)\.001$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex PartRarPrefixRegex = new(@"^(.+)\.part0*1\.rar$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex MultiVolume001PrefixRegex = new(@"^(.+\.(?:7z|zip))\.001$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex SevenZipPercentRegex = new(@"^\s*(\d{1,3})%", RegexOptions.Compiled);

        private readonly IFileSystem _fileSystem;
        private readonly AppSettings? _settings;
        private readonly Action? _saveSettingsCallback;

        public ArchiveExtractor(IFileSystem? fileSystem = null, AppSettings? settings = null, Action? saveSettingsCallback = null)
        {
            _fileSystem = fileSystem ?? new FileSystem();
            _settings = settings;
            _saveSettingsCallback = saveSettingsCallback;
        }

        public static readonly string[] ArchiveExtensions = { ".zip", ".rar", ".7z" };

        public static bool IsArchive(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;

            var fileName = Path.GetFileName(path).ToLowerInvariant();
            var ext = Path.GetExtension(fileName);

            if (!string.IsNullOrEmpty(ext) && ArchiveExtensions.Contains(ext))
            {
                var match = PartRarRegex.Match(fileName);
                if (match.Success)
                {
                    if (int.TryParse(match.Groups[1].Value, out int partNum))
                    {
                        return partNum == 1;
                    }
                }
                return true;
            }

            if (MultiVolume001Regex.IsMatch(fileName))
            {
                return true;
            }

            return false;
        }

        public static IReadOnlyList<string> GetRelatedArchiveVolumes(string archivePath, IFileSystem? fileSystem = null)
        {
            var fs = fileSystem ?? new FileSystem();
            var result = new List<string> { archivePath };

            var dir = fs.Path.GetDirectoryName(archivePath);
            var fileName = fs.Path.GetFileName(archivePath);
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(fileName) || !fs.Directory.Exists(dir))
            {
                return result;
            }

            Regex? siblingPattern = null;
            var partRarMatch = PartRarPrefixRegex.Match(fileName);
            if (partRarMatch.Success)
            {
                var prefix = Regex.Escape(partRarMatch.Groups[1].Value);
                siblingPattern = new Regex($@"^{prefix}\.part\d+\.rar$", RegexOptions.IgnoreCase);
            }
            else
            {
                var vol001Match = MultiVolume001PrefixRegex.Match(fileName);
                if (vol001Match.Success)
                {
                    var prefix = Regex.Escape(vol001Match.Groups[1].Value);
                    siblingPattern = new Regex($@"^{prefix}\.\d{{3,}}$", RegexOptions.IgnoreCase);
                }
                else if (fileName.EndsWith(".rar", StringComparison.OrdinalIgnoreCase))
                {
                    var baseName = Regex.Escape(fs.Path.GetFileNameWithoutExtension(fileName));
                    siblingPattern = new Regex($@"^{baseName}\.r\d{{2,}}$", RegexOptions.IgnoreCase);
                }
            }

            if (siblingPattern != null)
            {
                foreach (var file in fs.Directory.GetFiles(dir))
                {
                    var candidateName = fs.Path.GetFileName(file);
                    if (siblingPattern.IsMatch(candidateName) &&
                        !result.Any(existing => string.Equals(existing, file, StringComparison.OrdinalIgnoreCase)))
                    {
                        result.Add(file);
                    }
                }
            }

            return result;
        }

        public string ResolveSafeOutputPath(string targetDir, string entryFileName)
        {
            var sep = _fileSystem.Path.DirectorySeparatorChar;
            var normalizedRelative = entryFileName
                .Replace('/', sep)
                .Replace('\\', sep)
                .TrimStart(sep);

            var fullTargetDir = _fileSystem.Path.GetFullPath(targetDir)
                .TrimEnd(_fileSystem.Path.DirectorySeparatorChar, _fileSystem.Path.AltDirectorySeparatorChar);
            var combined = _fileSystem.Path.Combine(fullTargetDir, normalizedRelative);
            var fullOutputPath = _fileSystem.Path.GetFullPath(combined);

            if (!string.Equals(fullOutputPath, fullTargetDir, StringComparison.OrdinalIgnoreCase) &&
                !fullOutputPath.StartsWith(fullTargetDir + sep, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Unsafe archive entry path outside target directory: {entryFileName}");
            }

            return fullOutputPath;
        }

        public string? ExtractToSandbox(
            string archivePath,
            string? baseSandboxPath = null,
            Action<string>? logCallback = null,
            Action<int>? progressCallback = null,
            Func<string, string?>? passwordProvider = null,
            Action<int>? percentCallback = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            baseSandboxPath ??= _fileSystem.Path.Combine(_fileSystem.Path.GetTempPath(), "msfs_mod_extraction");

            var archiveName = _fileSystem.Path.GetFileNameWithoutExtension(archivePath);
            var targetDir = _fileSystem.Path.Combine(baseSandboxPath, archiveName);
            int counter = 1;
            while (_fileSystem.Directory.Exists(targetDir))
            {
                targetDir = _fileSystem.Path.Combine(baseSandboxPath, $"{archiveName}_{counter}");
                counter++;
            }
            _fileSystem.Directory.CreateDirectory(targetDir);

            var exePath = Find7ZipExecutable();
            if (exePath != null)
            {
                try
                {
                    // Fast header-only encryption check (<20ms via '7z l -slt', zero payload decompression!)
                    bool needsPassword = NeedsPasswordFast(exePath, archivePath, out bool headerListSucceeded);

                    if (needsPassword)
                    {
                        string? password = null;
                        bool autoFillSucceeded = false;

                        if (_settings != null && _settings.TryDefaultPassword)
                        {
                            var autoPassword = _settings.PasswordSource == "LastUsed"
                                ? _settings.LastUsedPassword
                                : _settings.DefaultPassword;

                            if (!string.IsNullOrEmpty(autoPassword))
                            {
                                logCallback?.Invoke($"Attempting auto-fill password (source: {_settings.PasswordSource})...");
                                var autoArgs = $"x -mmt=on -bsp1 -p\"{autoPassword}\" -y \"{archivePath}\" -o\"{targetDir}\"";
                                if (Run7ZipWithProgress(exePath, autoArgs, out _, out _, percentCallback, cancellationToken))
                                {
                                    password = autoPassword;
                                    autoFillSucceeded = true;
                                    logCallback?.Invoke("Auto-fill password succeeded.");
                                }
                                else
                                {
                                    logCallback?.Invoke("Auto-fill password failed.");
                                }
                            }
                        }

                        if (!autoFillSucceeded)
                        {
                            if (passwordProvider == null)
                            {
                                logCallback?.Invoke("Archive is password protected, but no password provider was supplied.");
                                CleanupSandboxDir(targetDir);
                                return null;
                            }

                            password = passwordProvider(archivePath);
                            if (password == null)
                            {
                                logCallback?.Invoke("Extraction cancelled by user (password required).");
                                CleanupSandboxDir(targetDir);
                                return null;
                            }

                            logCallback?.Invoke("Extracting using multi-threaded 7-Zip...");
                            var finalArgs = $"x -mmt=on -bsp1 -p\"{password}\" -y \"{archivePath}\" -o\"{targetDir}\"";
                            if (!Run7ZipWithProgress(exePath, finalArgs, out var stdOut, out var stdErr, percentCallback, cancellationToken))
                            {
                                logCallback?.Invoke($"7-Zip extraction failed: {stdErr} {stdOut}");
                                CleanupSandboxDir(targetDir);
                                return null;
                            }
                        }

                        UpdateSavedPasswordState(password);
                        percentCallback?.Invoke(100);
                        return targetDir;
                    }
                    else if (headerListSucceeded)
                    {
                        // Fast native multi-threaded 7-Zip extraction for unencrypted archives (single decompression pass!)
                        var extractArgs = $"x -mmt=on -bsp1 -p\"\" -y \"{archivePath}\" -o\"{targetDir}\"";
                        if (Run7ZipWithProgress(exePath, extractArgs, out var stdOut, out var stdErr, percentCallback, cancellationToken))
                        {
                            percentCallback?.Invoke(100);
                            return targetDir;
                        }

                        logCallback?.Invoke($"7-Zip extraction reported an error: {stdErr} {stdOut}");
                        CleanupSandboxDir(targetDir);
                        return null;
                    }
                }
                catch (OperationCanceledException)
                {
                    CleanupSandboxDir(targetDir);
                    throw;
                }
                catch (Exception ex)
                {
                    logCallback?.Invoke($"Error during 7-Zip extraction: {ex.Message}");
                }
            }

            // Native .NET ZipArchive fast path when 7z.exe is not installed and file is a standard .zip
            if (_fileSystem is FileSystem &&
                archivePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using var fsStream = _fileSystem.File.OpenRead(archivePath);
                    using var zip = new ZipArchive(fsStream, ZipArchiveMode.Read);
                    int totalEntries = Math.Max(1, zip.Entries.Count);
                    int extracted = 0;

                    foreach (var entry in zip.Entries)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var outputPath = ResolveSafeOutputPath(targetDir, entry.FullName);

                        if (string.IsNullOrEmpty(entry.Name))
                        {
                            if (!_fileSystem.Directory.Exists(outputPath))
                                _fileSystem.Directory.CreateDirectory(outputPath);
                            continue;
                        }

                        var outDir = _fileSystem.Path.GetDirectoryName(outputPath);
                        if (!string.IsNullOrEmpty(outDir) && !_fileSystem.Directory.Exists(outDir))
                        {
                            _fileSystem.Directory.CreateDirectory(outDir);
                        }

                        entry.ExtractToFile(outputPath, overwrite: true);
                        extracted++;
                        if (extracted % 25 == 0 || extracted == totalEntries)
                        {
                            progressCallback?.Invoke(extracted);
                            percentCallback?.Invoke((int)Math.Round(extracted * 100.0 / totalEntries));
                        }
                    }

                    percentCallback?.Invoke(100);
                    return targetDir;
                }
                catch (OperationCanceledException)
                {
                    CleanupSandboxDir(targetDir);
                    throw;
                }
                catch
                {
                    // Fall through to SevenZipExtractor (e.g., encrypted zip or Zip64 edge case)
                }
            }

            // Fallback: SevenZipExtractor for .rar / .7z when 7z.exe is not installed (or mock filesystem tests)
            try
            {
                using var stream = _fileSystem.File.OpenRead(archivePath);
                using var archive = new ArchiveFile(stream);

                string? password = null;
                if (archive.Entries.Any(e => e.IsEncrypted))
                {
                    if (_settings != null && _settings.TryDefaultPassword)
                    {
                        var candidate = _settings.PasswordSource == "LastUsed"
                            ? _settings.LastUsedPassword
                            : _settings.DefaultPassword;
                        if (!string.IsNullOrEmpty(candidate))
                        {
                            password = candidate;
                        }
                    }

                    if (string.IsNullOrEmpty(password))
                    {
                        if (passwordProvider == null)
                        {
                            throw new InvalidOperationException("Archive is password protected, but no password provider was supplied.");
                        }
                        password = passwordProvider(archivePath);
                        if (password == null)
                        {
                            CleanupSandboxDir(targetDir);
                            return null;
                        }
                    }
                }

                int total = Math.Max(1, archive.Entries.Count);
                int count = 0;

                archive.Extract(entry =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var outputPath = ResolveSafeOutputPath(targetDir, entry.FileName);

                    if (entry.IsFolder)
                    {
                        if (!_fileSystem.Directory.Exists(outputPath))
                        {
                            _fileSystem.Directory.CreateDirectory(outputPath);
                        }
                        return null;
                    }

                    count++;
                    if (count % 25 == 0 || count == total)
                    {
                        progressCallback?.Invoke(count);
                        percentCallback?.Invoke((int)Math.Round(count * 100.0 / total));
                    }

                    var outputDir = _fileSystem.Path.GetDirectoryName(outputPath);
                    if (outputDir != null && !_fileSystem.Directory.Exists(outputDir))
                    {
                        _fileSystem.Directory.CreateDirectory(outputDir);
                    }

                    return outputPath;
                }, password);

                if (password != null)
                {
                    UpdateSavedPasswordState(password);
                }

                percentCallback?.Invoke(100);
                return targetDir;
            }
            catch (OperationCanceledException)
            {
                CleanupSandboxDir(targetDir);
                throw;
            }
            catch (Exception ex)
            {
                logCallback?.Invoke($"Error extracting {archivePath}: {ex.Message}");
                CleanupSandboxDir(targetDir);
                return null;
            }
        }

        private void UpdateSavedPasswordState(string? password)
        {
            if (_settings == null) return;

            if (_settings.TryDefaultPassword && _settings.PasswordSource == "LastUsed" && password != null)
            {
                if (_settings.LastUsedPassword != password)
                {
                    _settings.LastUsedPassword = password;
                    _saveSettingsCallback?.Invoke();
                }
            }
            else if (!string.IsNullOrEmpty(_settings.LastUsedPassword))
            {
                _settings.LastUsedPassword = string.Empty;
                _saveSettingsCallback?.Invoke();
            }
        }

        private void CleanupSandboxDir(string targetDir)
        {
            try
            {
                if (_fileSystem.Directory.Exists(targetDir))
                {
                    _fileSystem.Directory.Delete(targetDir, true);
                }
            }
            catch { }
        }

        private bool NeedsPasswordFast(string exePath, string archivePath, out bool listSucceeded)
        {
            // 'l -slt' inspects archive headers/metadata in milliseconds without decompressing file contents!
            var listArgs = $"l -slt -p\"\" -y \"{archivePath}\"";
            listSucceeded = Run7ZipProcess(exePath, listArgs, out var stdOut, out var stdErr);

            if (!listSucceeded)
            {
                if (ContainsPasswordError(stdOut) || ContainsPasswordError(stdErr))
                {
                    return true;
                }
                return false;
            }

            return stdOut.Contains("Encrypted = +", StringComparison.OrdinalIgnoreCase);
        }

        private static bool ContainsPasswordError(string text)
        {
            return text.Contains("encrypted", StringComparison.OrdinalIgnoreCase) ||
                   text.Contains("Wrong password", StringComparison.OrdinalIgnoreCase) ||
                   text.Contains("Enter password", StringComparison.OrdinalIgnoreCase);
        }

        protected virtual string? Find7ZipExecutable()
        {
            var paths = new[]
            {
                @"C:\Program Files\7-Zip\7z.exe",
                @"C:\Program Files (x86)\7-Zip\7z.exe"
            };

            foreach (var path in paths)
            {
                if (_fileSystem.File.Exists(path))
                {
                    return path;
                }
            }

            try
            {
                var pathEnv = Environment.GetEnvironmentVariable("PATH");
                if (!string.IsNullOrEmpty(pathEnv))
                {
                    foreach (var dir in pathEnv.Split(Path.PathSeparator))
                    {
                        var fullPath = Path.Combine(dir.Trim('"', ' '), "7z.exe");
                        if (_fileSystem.File.Exists(fullPath))
                        {
                            return fullPath;
                        }
                    }
                }
            }
            catch { }

            return null;
        }

        protected virtual bool Run7ZipWithProgress(
            string exePath,
            string arguments,
            out string stdOut,
            out string stdErr,
            Action<int>? percentCallback,
            CancellationToken cancellationToken)
        {
            // If a subclass overrode Run7ZipProcess (such as unit tests), delegate unless running real 7z.exe with progress
            if (GetType() != typeof(ArchiveExtractor))
            {
                return Run7ZipProcess(exePath, arguments, out stdOut, out stdErr);
            }

            stdOut = string.Empty;
            stdErr = string.Empty;
            try
            {
                var startInfo = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = arguments,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using var process = System.Diagnostics.Process.Start(startInfo);
                if (process == null) return false;

                using var reg = cancellationToken.Register(() =>
                {
                    try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
                });

                var outBuilder = new StringBuilder();
                int lastReportedPercent = -1;

                var stdOutTask = Task.Run(() =>
                {
                    string? line;
                    while ((line = process.StandardOutput.ReadLine()) != null)
                    {
                        outBuilder.AppendLine(line);
                        if (percentCallback != null)
                        {
                            var match = SevenZipPercentRegex.Match(line);
                            if (match.Success && int.TryParse(match.Groups[1].Value, out int pct))
                            {
                                pct = Math.Clamp(pct, 0, 100);
                                if (pct != lastReportedPercent)
                                {
                                    lastReportedPercent = pct;
                                    percentCallback(pct);
                                }
                            }
                        }
                    }
                });

                var stdErrTask = Task.Run(() => process.StandardError.ReadToEnd());

                Task.WaitAll(stdOutTask, stdErrTask);
                process.WaitForExit();

                cancellationToken.ThrowIfCancellationRequested();

                stdOut = outBuilder.ToString();
                stdErr = stdErrTask.Result;
                return process.ExitCode == 0;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                stdErr = ex.Message;
                return false;
            }
        }

        protected virtual bool Run7ZipProcess(string exePath, string arguments, out string stdOut, out string stdErr)
        {
            return Run7ZipWithProgress(exePath, arguments, out stdOut, out stdErr, null, CancellationToken.None);
        }
    }
}
