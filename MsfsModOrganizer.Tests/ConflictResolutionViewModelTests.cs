using System;
using System.Collections.Generic;
using System.IO.Abstractions.TestingHelpers;
using FluentAssertions;
using Moq;
using MsfsModOrganizer.Models;
using MsfsModOrganizer.Services;
using MsfsModOrganizer.ViewModels;
using Xunit;

namespace MsfsModOrganizer.Tests
{
    public class ConflictResolutionViewModelTests
    {
        private static Mod CreateMod(string name, string path, string targetPath, string version = "1.0.0") =>
            new Mod(path, name)
            {
                Category = "scenery",
                PackageVersion = version,
                TargetPath = targetPath
            };

        [Fact]
        public void Constructor_EmptyTargetMods_ThrowsArgumentException()
        {
            Action act = () => new ConflictResolutionViewModel(new List<Mod>(), new List<Mod>());

            act.Should().Throw<ArgumentException>()
               .WithMessage("*At least one target mod is required*");
        }

        [Fact]
        public void SingleMode_PropertiesAndDescriptions_ReflectAvailableResolutions()
        {
            var incoming = CreateMod("flytampa-eham", @"C:\src\flytampa-eham", @"C:\tgt\Scenery\Europe\Netherlands\flytampa-eham", "2.0.0");
            var otherSrc = CreateMod("aerosoft-eham", @"C:\src\aerosoft-eham", @"C:\tgt\Scenery\Europe\Netherlands\aerosoft-eham", "1.5.0");
            var targetMod = CreateMod("old-eham", @"C:\tgt\Scenery\Europe\Netherlands\old-eham", "", "1.0.0");

            incoming.IsConflict = true;
            incoming.ConflictReason = "Airport ICAO EHAM collision";
            incoming.ConflictTypes.Add(ConflictType.SourceIcaoCollision);
            incoming.ConflictTypes.Add(ConflictType.TargetIcaoCollision);
            incoming.ConflictingSourceMods.Add(otherSrc);
            incoming.ConflictingTargetMods.Add(targetMod);

            var fs = new MockFileSystem();
            var overrides = new OverrideManager(@"C:\cfg\overrides.json", fs);
            var vm = new ConflictResolutionViewModel(incoming, new List<Mod> { incoming, otherSrc }, overrides: overrides);

            vm.IsSingleMode.Should().BeTrue();
            vm.IsBatchMode.Should().BeFalse();
            vm.HeaderLabel.Should().Be("INCOMING MOD");
            vm.HeaderTitle.Should().Be("flytampa-eham");
            vm.ProblemText.Should().Be("Airport ICAO EHAM collision");
            vm.DeleteThisButtonText.Should().Be("DELETE THIS MOD FROM SOURCE...");
            vm.HasSourceConflicts.Should().BeTrue();
            vm.HasTargetConflicts.Should().BeTrue();
            vm.CanReplaceTarget.Should().BeTrue();
            vm.CanKeepThisSkipOthers.Should().BeTrue();
            vm.CanInstallAnyway.Should().BeTrue();
            vm.CanMarkAsAddonFix.Should().BeTrue();
            vm.ReplaceTargetDescription.Should().Contain("old-eham").And.Contain("flytampa-eham");
            vm.KeepThisSkipOthersDescription.Should().Contain("aerosoft-eham");
            vm.InstallAnywayDescription.Should().Contain("without deleting anything");
        }

        [Fact]
        public void ExactPathCollisionOrDowngrade_DisablesInstallAnywayAndAddonFix()
        {
            var incoming = CreateMod("kjfk-scenery", @"C:\src\kjfk", @"C:\tgt\kjfk", "1.0.0");
            incoming.ExistingInstalledPath = @"C:\tgt\kjfk";
            incoming.ConflictTypes.Add(ConflictType.TargetDowngrade);

            var fs = new MockFileSystem();
            var overrides = new OverrideManager(@"C:\cfg\overrides.json", fs);
            var vm = new ConflictResolutionViewModel(incoming, new List<Mod> { incoming }, overrides: overrides);

            vm.HasExactTargetPathCollision.Should().BeTrue();
            vm.CanInstallAnyway.Should().BeFalse();
            vm.CanMarkAsAddonFix.Should().BeFalse();
            vm.CanReplaceTarget.Should().BeTrue();
            vm.ReplaceTargetDescription.Should().Contain(@"C:\tgt\kjfk");
            vm.InstallAnywayDescription.Should().Contain("exact same folder name");
            vm.KeepThisSkipOthersDescription.Should().Contain("Not applicable");
        }

        [Fact]
        public void RadioFlagProperties_SynchronizeSelectionAndRaisePropertyChanged()
        {
            var incoming = CreateMod("mod-a", @"C:\src\mod-a", @"C:\tgt\mod-a");
            var other = CreateMod("mod-b", @"C:\src\mod-b", @"C:\tgt\mod-b");
            var target = CreateMod("mod-t", @"C:\tgt\mod-t", "");
            incoming.ConflictingSourceMods.Add(other);
            incoming.ConflictingTargetMods.Add(target);

            var vm = new ConflictResolutionViewModel(incoming, new List<Mod> { incoming, other });
            var notified = new List<string>();
            vm.PropertyChanged += (_, e) => { if (e.PropertyName != null) notified.Add(e.PropertyName); };

            vm.IsReplaceTargetSelected = true;
            vm.SelectedResolution.Should().Be(ConflictResolution.ReplaceTarget);
            vm.IsReplaceTargetSelected.Should().BeTrue();
            vm.IsSkipSelected.Should().BeFalse();

            vm.IsKeepThisSkipOthersSelected = true;
            vm.SelectedResolution.Should().Be(ConflictResolution.KeepThisSkipOthers);

            vm.IsInstallAnywaySelected = true;
            vm.SelectedResolution.Should().Be(ConflictResolution.InstallAnyway);

            vm.IsMarkAsAddonFixSelected = true;
            vm.MarkAsPermanentAddonFix.Should().BeTrue();
            vm.SelectedResolution.Should().Be(ConflictResolution.InstallAnyway);
            vm.IsInstallAnywaySelected.Should().BeFalse();

            vm.IsSkipSelected = true;
            vm.MarkAsPermanentAddonFix.Should().BeFalse();
            vm.SelectedResolution.Should().Be(ConflictResolution.Skip);
            notified.Should().Contain(nameof(vm.IsMarkAsAddonFixSelected));
        }

        [Fact]
        public void ApplyResolution_KeepThisSkipOthers_SkipsConflictingDuplicatesAndInvokesRecheckMock()
        {
            var preferred = CreateMod("inibuilds-kjfk", @"C:\src\v2\inibuilds-kjfk", @"C:\tgt\inibuilds-kjfk", "2.0.0");
            var olderDup = CreateMod("inibuilds-kjfk", @"C:\src\v1\inibuilds-kjfk", @"C:\tgt\inibuilds-kjfk", "1.0.0");
            var otherIcao = CreateMod("other-kjfk", @"C:\src\other-kjfk", @"C:\tgt\other-kjfk", "1.0.0");

            preferred.IsConflict = true;
            preferred.ConflictTypes.Add(ConflictType.SourceDuplicateName);
            preferred.ConflictingSourceMods.Add(olderDup);
            preferred.ConflictingSourceMods.Add(otherIcao);

            var recheckMock = new Mock<Action>();
            var allMods = new List<Mod> { preferred, olderDup, otherIcao };
            var vm = new ConflictResolutionViewModel(preferred, allMods, recheckConflicts: recheckMock.Object);

            vm.IsKeepThisSkipOthersSelected = true;
            vm.ApplyResolution();

            recheckMock.Verify(a => a(), Times.Once);
            preferred.IsManuallySelectedVersion.Should().BeTrue();
            preferred.Resolution.Should().Be(ConflictResolution.KeepThisSkipOthers);
            olderDup.Resolution.Should().Be(ConflictResolution.Skip);
            otherIcao.Resolution.Should().Be(ConflictResolution.Skip);
        }

        [Fact]
        public void ApplyResolution_MarkAsPermanentAddonFix_SavesOverrideAndInvokesRecheckMock()
        {
            var gsxProfile = CreateMod("eham-gsx-profile", @"C:\src\eham-gsx-profile", @"C:\tgt\eham-gsx-profile");
            var existingAirport = CreateMod("flytampa-eham", @"C:\tgt\flytampa-eham", "");
            gsxProfile.IsConflict = true;
            gsxProfile.ConflictingTargetMods.Add(existingAirport);

            var fs = new MockFileSystem();
            var overrides = new OverrideManager(@"C:\cfg\overrides.json", fs);
            var recheckMock = new Mock<Action>();

            var vm = new ConflictResolutionViewModel(
                gsxProfile,
                new List<Mod> { gsxProfile },
                recheckConflicts: recheckMock.Object,
                overrides: overrides);

            vm.IsMarkAsAddonFixSelected = true;
            vm.ApplyResolution();

            recheckMock.Verify(a => a(), Times.Once);
            gsxProfile.IgnoreIcaoConflict.Should().BeTrue();
            overrides.GetOverride("eham-gsx-profile", "ignore_icao_conflict").Should().Be("true");
            fs.File.Exists(@"C:\cfg\overrides.json").Should().BeTrue();
        }

        [Fact]
        public void BatchMode_ApplyReplaceTargetAndSkip_HandlesMultipleModsCleanly()
        {
            var mod1 = CreateMod("mod-1", @"C:\src\mod-1", @"C:\tgt\mod-1");
            var mod2 = CreateMod("mod-2", @"C:\src\mod-2", @"C:\tgt\mod-2");
            var target1 = CreateMod("old-1", @"C:\tgt\old-1", "");
            var srcOther = CreateMod("other-src", @"C:\src\other-src", @"C:\tgt\other-src");

            mod1.IsConflict = true;
            mod1.ConflictReason = "Target overlap";
            mod1.ConflictingTargetMods.Add(target1);
            mod2.IsConflict = true;
            mod2.ConflictReason = "Source overlap";
            mod2.ConflictingSourceMods.Add(srcOther);

            var recheckMock = new Mock<Action>();
            var vm = new ConflictResolutionViewModel(
                new List<Mod> { mod1, mod2 },
                new List<Mod> { mod1, mod2, srcOther },
                recheckConflicts: recheckMock.Object);

            vm.IsBatchMode.Should().BeTrue();
            vm.HeaderLabel.Should().Be("SELECTED MODS (BATCH)");
            vm.HeaderTitle.Should().Be("2 mods selected");
            vm.DeleteThisButtonText.Should().Be("DELETE 2 SELECTED FROM SOURCE...");
            vm.ProblemText.Should().Contain("mod-1").And.Contain("mod-2");
            vm.ReplaceTargetDescription.Should().Contain("1 selected mod(s)");
            vm.KeepThisSkipOthersDescription.Should().Contain("2 selected mod(s)");

            vm.IsReplaceTargetSelected = true;
            vm.ApplyResolution();
            mod1.Resolution.Should().Be(ConflictResolution.ReplaceTarget);

            vm.IsSkipSelected = true;
            vm.ApplyResolution();
            mod1.Resolution.Should().Be(ConflictResolution.Skip);
            mod2.Resolution.Should().Be(ConflictResolution.Skip);
            recheckMock.Verify(a => a(), Times.Exactly(2));
        }

        [Fact]
        public void DeleteThisModAndOtherSourceMod_InvokeDeleteCallbackMockAndUpdateCollections()
        {
            var incoming = CreateMod("mod-a", @"C:\src\mod-a", @"C:\tgt\mod-a");
            var otherSrc = CreateMod("mod-b", @"C:\src\mod-b", @"C:\tgt\mod-b");
            incoming.ConflictingSourceMods.Add(otherSrc);

            var deleteMock = new Mock<Func<Mod, bool>>();
            deleteMock.Setup(f => f(otherSrc)).Returns(true);
            deleteMock.Setup(f => f(incoming)).Returns(true);

            var vm = new ConflictResolutionViewModel(
                incoming,
                new List<Mod> { incoming, otherSrc },
                deleteSourceModFunc: deleteMock.Object);

            vm.DeleteOtherSourceMod(null).Should().BeFalse();
            vm.DeleteOtherSourceMod(otherSrc).Should().BeTrue();
            vm.ConflictingSourceMods.Should().BeEmpty();
            vm.HasSourceConflicts.Should().BeFalse();

            vm.DeleteThisModFromSource().Should().BeTrue();
            vm.ModDeletedFromSource.Should().BeTrue();

            deleteMock.Verify(f => f(otherSrc), Times.Once);
            deleteMock.Verify(f => f(incoming), Times.Once);
        }

        [Fact]
        public void DeleteMethods_WithoutCallback_ReturnFalseSafely()
        {
            var incoming = CreateMod("mod-a", @"C:\src\mod-a", @"C:\tgt\mod-a");
            var otherSrc = CreateMod("mod-b", @"C:\src\mod-b", @"C:\tgt\mod-b");
            var vm = new ConflictResolutionViewModel(incoming, new List<Mod> { incoming, otherSrc });

            vm.DeleteThisModFromSource().Should().BeFalse();
            vm.DeleteOtherSourceMod(otherSrc).Should().BeFalse();
            vm.ModDeletedFromSource.Should().BeFalse();
        }
    }
}
