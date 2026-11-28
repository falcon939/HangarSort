using Xunit;
using FluentAssertions;
using MsfsModOrganizer.Services;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System;

namespace MsfsModOrganizer.Tests
{
    public class ArchiveExtractorTests
    {
        private readonly MockFileSystem _fileSystem;
        private readonly ArchiveExtractor _sut;
        private const string TempRoot = @"C:\msfs_archive_test";
        public ArchiveExtractorTests()
        {
            _fileSystem = new MockFileSystem();
            _fileSystem.Directory.CreateDirectory(TempRoot);
            _sut = new ArchiveExtractor(_fileSystem);
        }

        [Theory]
        [InlineData("test.zip", true)]
        [InlineData("test.rar", true)]
        [InlineData("test.7z", true)]
        [InlineData("test.ZIP", true)]
        [InlineData("test.txt", false)]
        [InlineData("test.manifest.json", false)]
        [InlineData("noextension", false)]
        [InlineData("test.part1.rar", true)]
        [InlineData("test.part01.rar", true)]
        [InlineData("test.part2.rar", false)]
        [InlineData("test.part02.rar", false)]
        [InlineData("test.7z.001", true)]
        [InlineData("test.7z.002", false)]
        [InlineData("test.zip.001", true)]
        [InlineData("test.zip.002", false)]
        public void IsArchive_CorrectlyIdentifiesExtensions(string fileName, bool expected)
        {
            ArchiveExtractor.IsArchive(fileName).Should().Be(expected);
        }

        [Fact]
        public void ExtractToSandbox_CreatesUniqueDirectory()
        {
            // Arrange
            var dummyFile = _fileSystem.Path.Combine(TempRoot, "test.zip");
            _fileSystem.File.WriteAllText(dummyFile, "not a real zip");

            // Act
            // In MockFileSystem, this will just attempt to open the "stream" but SevenZipExtractor might fail 
            // We want to check that the sandbox directory was ATTEMPTED
            var result = _sut.ExtractToSandbox(dummyFile, TempRoot);

            // Assert
            if (result == null)
            {
                // On failure, it should have cleaned up the directory
                var dirs = _fileSystem.Directory.GetDirectories(TempRoot);
                dirs.Should().BeEmpty();
            }
            else
            {
                result.Should().Contain(TempRoot);
                _fileSystem.Directory.Exists(result).Should().BeTrue();
            }
        }

        [Fact]
        public void ExtractToSandbox_WithCorrectDefaultPassword_SucceedsWithoutPrompt()
        {
            // Arrange
            var dummyFile = _fileSystem.Path.Combine(TempRoot, "test.zip");
            _fileSystem.File.WriteAllText(dummyFile, "dummy");

            var settings = new AppSettings
            {
                TryDefaultPassword = true,
                PasswordSource = "Default",
                DefaultPassword = "SecretDefaultPassword",
                LastUsedPassword = "OldLastUsed"
            };

            bool saveCalled = false;
            Action saveCallback = () => { saveCalled = true; };

            var extractor = new TestableArchiveExtractor(_fileSystem, settings, saveCallback);

            bool promptCalled = false;
            Func<string, string?> passwordProvider = (path) =>
            {
                promptCalled = true;
                return "SecretDefaultPassword";
            };

            extractor.ProcessHandler = (args) =>
            {
                // Fast header list command checks if archive is encrypted
                if (args.StartsWith("l "))
                {
                    return (false, "", "ERROR: Archive is encrypted, select password");
                }
                // If it is extracting with the correct password, succeed
                if (args.Contains("-p\"SecretDefaultPassword\""))
                {
                    return (true, "All OK", "");
                }
                return (false, "", "Wrong password");
            };

            // Act
            var result = extractor.ExtractToSandbox(dummyFile, TempRoot, passwordProvider: passwordProvider);

            // Assert
            result.Should().NotBeNull();
            promptCalled.Should().BeFalse(); // No prompt shown!
            saveCalled.Should().BeTrue(); // Save called because we cleared LastUsedPassword
            settings.LastUsedPassword.Should().BeEmpty(); // Since source is "Default", LastUsedPassword must be empty/cleared to prevent leakage
        }

        [Fact]
        public void ExtractToSandbox_WithWrongDefaultPassword_PromptsAndSucceedsWithCorrectPassword()
        {
            // Arrange
            var dummyFile = _fileSystem.Path.Combine(TempRoot, "test.zip");
            _fileSystem.File.WriteAllText(dummyFile, "dummy");

            var settings = new AppSettings
            {
                TryDefaultPassword = true,
                PasswordSource = "Default",
                DefaultPassword = "WrongDefaultPassword"
            };

            bool saveCalled = false;
            Action saveCallback = () => { saveCalled = true; };

            var extractor = new TestableArchiveExtractor(_fileSystem, settings, saveCallback);

            bool promptCalled = false;
            Func<string, string?> passwordProvider = (path) =>
            {
                promptCalled = true;
                return "CorrectUserPassword";
            };

            extractor.ProcessHandler = (args) =>
            {
                if (args.StartsWith("l "))
                {
                    return (false, "", "ERROR: Archive is encrypted");
                }
                if (args.Contains("-p\"CorrectUserPassword\""))
                {
                    return (true, "All OK", "");
                }
                return (false, "", "Wrong password");
            };

            // Act
            var result = extractor.ExtractToSandbox(dummyFile, TempRoot, passwordProvider: passwordProvider);

            // Assert
            result.Should().NotBeNull();
            promptCalled.Should().BeTrue(); // Prompt was shown!
            saveCalled.Should().BeFalse(); // Save not called because LastUsed was not updated/saved
            settings.LastUsedPassword.Should().BeEmpty(); // Still empty because PasswordSource is "Default"
        }

        [Fact]
        public void ExtractToSandbox_WithLastUsedPasswordEnabled_SavesPasswordAndUsesItOnNextExtraction()
        {
            // Arrange
            var dummyFile1 = _fileSystem.Path.Combine(TempRoot, "test1.zip");
            var dummyFile2 = _fileSystem.Path.Combine(TempRoot, "test2.zip");
            _fileSystem.File.WriteAllText(dummyFile1, "dummy1");
            _fileSystem.File.WriteAllText(dummyFile2, "dummy2");

            var settings = new AppSettings
            {
                TryDefaultPassword = true,
                PasswordSource = "LastUsed",
                LastUsedPassword = "" // empty initially
            };

            bool saveCalled = false;
            Action saveCallback = () => { saveCalled = true; };

            var extractor = new TestableArchiveExtractor(_fileSystem, settings, saveCallback);

            int promptCount = 0;
            Func<string, string?> passwordProvider = (path) =>
            {
                promptCount++;
                return "CorrectSharedPassword";
            };

            extractor.ProcessHandler = (args) =>
            {
                if (args.StartsWith("l "))
                {
                    return (false, "", "ERROR: Archive is encrypted");
                }
                if (args.Contains("-p\"CorrectSharedPassword\""))
                {
                    return (true, "All OK", "");
                }
                return (false, "", "Wrong password");
            };

            // Act - First run (should prompt and save password)
            var result1 = extractor.ExtractToSandbox(dummyFile1, TempRoot, passwordProvider: passwordProvider);

            // Assert first run
            result1.Should().NotBeNull();
            promptCount.Should().Be(1);
            saveCalled.Should().BeTrue();
            settings.LastUsedPassword.Should().Be("CorrectSharedPassword");

            // Reset callback verification
            saveCalled = false;

            // Act - Second run (should use last used password automatically and not prompt)
            var result2 = extractor.ExtractToSandbox(dummyFile2, TempRoot, passwordProvider: passwordProvider);

            // Assert second run
            result2.Should().NotBeNull();
            promptCount.Should().Be(1); // Still 1, did not increment!
            saveCalled.Should().BeFalse(); // Did not change, so not called again
            settings.LastUsedPassword.Should().Be("CorrectSharedPassword");
        }

        [Fact]
        public void ResolveSafeOutputPath_TraversalOutsideTarget_ThrowsInvalidOperationException()
        {
            var targetDir = _fileSystem.Path.Combine(TempRoot, "sandbox");
            _fileSystem.Directory.CreateDirectory(targetDir);

            Action act = () => _sut.ResolveSafeOutputPath(targetDir, @"..\..\evil.dll");

            act.Should().Throw<InvalidOperationException>()
               .WithMessage("*outside target directory*");
        }

        [Fact]
        public void ResolveSafeOutputPath_ValidNestedEntry_ResolvesInsideTarget()
        {
            var targetDir = _fileSystem.Path.Combine(TempRoot, "sandbox");
            _fileSystem.Directory.CreateDirectory(targetDir);

            var resolved = _sut.ResolveSafeOutputPath(targetDir, "my-mod/SimObjects/manifest.json");

            resolved.Should().StartWith(targetDir);
            resolved.Should().EndWith(@"my-mod\SimObjects\manifest.json");
        }

        [Fact]
        public void GetRelatedArchiveVolumes_PartRar_FindsAllParts()
        {
            var p1 = _fileSystem.Path.Combine(TempRoot, "scenery.part1.rar");
            var p2 = _fileSystem.Path.Combine(TempRoot, "scenery.part2.rar");
            var p3 = _fileSystem.Path.Combine(TempRoot, "scenery.part3.rar");
            var unrelated = _fileSystem.Path.Combine(TempRoot, "other.part1.rar");

            _fileSystem.File.WriteAllText(p1, "1");
            _fileSystem.File.WriteAllText(p2, "2");
            _fileSystem.File.WriteAllText(p3, "3");
            _fileSystem.File.WriteAllText(unrelated, "x");

            var volumes = ArchiveExtractor.GetRelatedArchiveVolumes(p1, _fileSystem);

            volumes.Should().BeEquivalentTo(new[] { p1, p2, p3 });
        }

        [Fact]
        public void GetRelatedArchiveVolumes_Split7z_FindsAllNumberedParts()
        {
            var p1 = _fileSystem.Path.Combine(TempRoot, "aircraft.7z.001");
            var p2 = _fileSystem.Path.Combine(TempRoot, "aircraft.7z.002");
            _fileSystem.File.WriteAllText(p1, "1");
            _fileSystem.File.WriteAllText(p2, "2");

            var volumes = ArchiveExtractor.GetRelatedArchiveVolumes(p1, _fileSystem);

            volumes.Should().BeEquivalentTo(new[] { p1, p2 });
        }

        [Fact]
        public void ExtractToSandbox_UnencryptedArchive_UsesFastHeaderCheckAndMultiThreaded7ZipDirectly()
        {
            var dummyFile = _fileSystem.Path.Combine(TempRoot, "fast_mod.rar");
            _fileSystem.File.WriteAllText(dummyFile, "dummy");

            var commandsCalled = new System.Collections.Generic.List<string>();
            var extractor = new TestableArchiveExtractor(_fileSystem, new AppSettings(), () => { })
            {
                ProcessHandler = (args) =>
                {
                    commandsCalled.Add(args);
                    if (args.StartsWith("l -slt"))
                    {
                        return (true, "Path = mod/manifest.json\nEncrypted = -", "");
                    }
                    if (args.StartsWith("x -mmt=on"))
                    {
                        return (true, "Everything is Ok", "");
                    }
                    return (false, "", "Unexpected command");
                }
            };

            var result = extractor.ExtractToSandbox(dummyFile, TempRoot);

            result.Should().NotBeNull();
            commandsCalled.Should().HaveCount(2);
            commandsCalled[0].Should().StartWith("l -slt");
            commandsCalled[1].Should().StartWith("x -mmt=on");
        }

        [Fact]
        public void ExtractToSandbox_EncryptedHeaderFlag_NoPasswordProvider_CleansUpAndReturnsNull()
        {
            var dummyFile = _fileSystem.Path.Combine(TempRoot, "locked.7z");
            _fileSystem.File.WriteAllText(dummyFile, "locked");

            var logs = new System.Collections.Generic.List<string>();
            var extractor = new TestableArchiveExtractor(_fileSystem, new AppSettings(), () => { })
            {
                ProcessHandler = args =>
                {
                    if (args.StartsWith("l -slt"))
                        return (true, "Path = secret.bgl\nEncrypted = +", "");
                    return (false, "", "Unexpected");
                }
            };

            var result = extractor.ExtractToSandbox(dummyFile, TempRoot, logCallback: logs.Add, passwordProvider: null);

            result.Should().BeNull();
            logs.Should().Contain(l => l.Contains("no password provider"));
            _fileSystem.Directory.GetDirectories(TempRoot).Should().BeEmpty();
        }

        [Fact]
        public void ExtractToSandbox_UserCancelsPasswordPrompt_InvokesProviderMockOnceAndCleansUp()
        {
            var dummyFile = _fileSystem.Path.Combine(TempRoot, "cancelled.7z");
            _fileSystem.File.WriteAllText(dummyFile, "locked");

            var passwordMock = new Moq.Mock<Func<string, string?>>();
            passwordMock.Setup(p => p(dummyFile)).Returns((string?)null);

            var extractor = new TestableArchiveExtractor(_fileSystem, new AppSettings(), () => { })
            {
                ProcessHandler = args => args.StartsWith("l -slt")
                    ? (false, "", "Wrong password")
                    : (false, "", "Failed")
            };

            var result = extractor.ExtractToSandbox(dummyFile, TempRoot, passwordProvider: passwordMock.Object);

            result.Should().BeNull();
            passwordMock.Verify(p => p(dummyFile), Moq.Times.Once);
            _fileSystem.Directory.GetDirectories(TempRoot).Should().BeEmpty();
        }

        [Fact]
        public void ExtractToSandbox_Unencrypted7ZipExtractionError_CleansUpAndReturnsNull()
        {
            var dummyFile = _fileSystem.Path.Combine(TempRoot, "corrupt.7z");
            _fileSystem.File.WriteAllText(dummyFile, "corrupt");

            var logs = new System.Collections.Generic.List<string>();
            var extractor = new TestableArchiveExtractor(_fileSystem, new AppSettings(), () => { })
            {
                ProcessHandler = args => args.StartsWith("l -slt")
                    ? (true, "Encrypted = -", "")
                    : (false, "", "Data Error : CRC Failed")
            };

            var result = extractor.ExtractToSandbox(dummyFile, TempRoot, logCallback: logs.Add);

            result.Should().BeNull();
            logs.Should().Contain(l => l.Contains("CRC Failed"));
            _fileSystem.Directory.GetDirectories(TempRoot).Should().BeEmpty();
        }

        [Fact]
        public void ExtractToSandbox_AlreadyCancelledToken_ThrowsOperationCanceledException()
        {
            using var cts = new System.Threading.CancellationTokenSource();
            cts.Cancel();

            Action act = () => _sut.ExtractToSandbox(@"C:\any\file.zip", TempRoot, cancellationToken: cts.Token);

            act.Should().Throw<OperationCanceledException>();
        }

        [Fact]
        public void GetRelatedArchiveVolumes_LegacyRarSplit_FindsR00AndR01Volumes()
        {
            var mainRar = _fileSystem.Path.Combine(TempRoot, "legacy_pack.rar");
            var r00 = _fileSystem.Path.Combine(TempRoot, "legacy_pack.r00");
            var r01 = _fileSystem.Path.Combine(TempRoot, "legacy_pack.r01");
            _fileSystem.File.WriteAllText(mainRar, "0");
            _fileSystem.File.WriteAllText(r00, "1");
            _fileSystem.File.WriteAllText(r01, "2");

            var volumes = ArchiveExtractor.GetRelatedArchiveVolumes(mainRar, _fileSystem);

            volumes.Should().BeEquivalentTo(new[] { mainRar, r00, r01 });
        }

        [Fact]
        public void ExtractToSandbox_NativeZipFastPath_ExtractsNestedEntriesAndReportsProgress()
        {
            var realTemp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"HangarSort_ZipTest_{Guid.NewGuid():N}");
            System.IO.Directory.CreateDirectory(realTemp);
            try
            {
                var zipPath = System.IO.Path.Combine(realTemp, "sample_mod.zip");
                using (var archive = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Create))
                {
                    archive.CreateEntry("my-mod/SimObjects/");
                    var entry = archive.CreateEntry("my-mod/manifest.json");
                    using var writer = new System.IO.StreamWriter(entry.Open());
                    writer.Write("""{"title":"Sample Mod","content_type":"SCENERY","package_version":"1.0.0"}""");
                }

                var extractor = new TestableArchiveExtractor(new FileSystem(), new AppSettings(), () => { })
                {
                    Mock7ZipPath = null // Force native .NET ZipArchive fast path!
                };

                var percents = new System.Collections.Generic.List<int>();
                var extractedDir = extractor.ExtractToSandbox(zipPath, System.IO.Path.Combine(realTemp, "sandbox"), percentCallback: percents.Add);

                extractedDir.Should().NotBeNull();
                System.IO.File.Exists(System.IO.Path.Combine(extractedDir!, "my-mod", "manifest.json")).Should().BeTrue();
                percents.Should().Contain(100);
            }
            finally
            {
                try { System.IO.Directory.Delete(realTemp, true); } catch { }
            }
        }

        private class TestableArchiveExtractor : ArchiveExtractor
        {
            public string? Mock7ZipPath { get; set; } = @"C:\mock\7z.exe";
            public Func<string, (bool Succeeded, string StdOut, string StdErr)>? ProcessHandler { get; set; }

            public TestableArchiveExtractor(IFileSystem fileSystem, AppSettings settings, Action saveCallback) 
                : base(fileSystem, settings, saveCallback) { }

            protected override string? Find7ZipExecutable() => Mock7ZipPath;

            protected override bool Run7ZipProcess(string exePath, string arguments, out string stdOut, out string stdErr)
            {
                if (ProcessHandler != null)
                {
                    var result = ProcessHandler(arguments);
                    stdOut = result.StdOut;
                    stdErr = result.StdErr;
                    return result.Succeeded;
                }
                stdOut = "";
                stdErr = "";
                return true;
            }
        }
    }
}
