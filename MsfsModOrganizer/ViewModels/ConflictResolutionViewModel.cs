using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MsfsModOrganizer.Models;

namespace MsfsModOrganizer.ViewModels
{
    public partial class ConflictResolutionViewModel : ObservableObject
    {
        private readonly IList<Mod> _allSourceMods;
        private readonly Action? _recheckConflicts;
        private readonly Func<Mod, bool>? _deleteSourceModFunc;
        private readonly Services.OverrideManager? _overrides;

        public IReadOnlyList<Mod> TargetMods { get; }
        public Mod Mod => TargetMods[0];
        public bool IsBatchMode => TargetMods.Count > 1;
        public bool IsSingleMode => TargetMods.Count == 1;

        public string HeaderLabel => IsBatchMode ? "SELECTED MODS (BATCH)" : "INCOMING MOD";
        public string HeaderTitle => IsBatchMode ? $"{TargetMods.Count} mods selected" : Mod.Name;

        public string ProblemText
        {
            get
            {
                if (!IsBatchMode) return !string.IsNullOrEmpty(Mod.ConflictReason) ? Mod.ConflictReason : Mod.StatusSummary;

                var reasons = TargetMods
                    .Where(m => !string.IsNullOrEmpty(m.ConflictReason))
                    .Select(m => $"• {m.Name}: {m.ConflictReason}")
                    .ToList();

                return reasons.Count > 0
                    ? string.Join("\n", reasons)
                    : $"Applying action to {TargetMods.Count} selected mods.";
            }
        }

        public string DeleteThisButtonText => IsBatchMode
            ? $"DELETE {TargetMods.Count} SELECTED FROM SOURCE..."
            : "DELETE THIS MOD FROM SOURCE...";

        public ObservableCollection<Mod> ConflictingSourceMods { get; }
        public ObservableCollection<Mod> ConflictingTargetMods { get; }

        public bool HasSourceConflicts => ConflictingSourceMods.Count > 0;
        public bool HasTargetConflicts => ConflictingTargetMods.Count > 0;

        public bool CanReplaceTarget =>
            TargetMods.Any(CanModReplaceTarget);

        public bool CanKeepThisSkipOthers =>
            TargetMods.Any(m => m.ConflictingSourceMods.Count > 0);

        public bool HasExactTargetPathCollision =>
            TargetMods.All(HasModExactTargetPathCollision);

        public bool CanInstallAnyway => !HasExactTargetPathCollision;

        private static bool CanModReplaceTarget(Mod m) =>
            m.ConflictingTargetMods.Count > 0 || !string.IsNullOrEmpty(m.ExistingInstalledPath);

        private static bool HasModExactTargetPathCollision(Mod m) =>
            (!string.IsNullOrEmpty(m.ExistingInstalledPath) &&
             string.Equals(m.ExistingInstalledPath, m.TargetPath, StringComparison.OrdinalIgnoreCase)) ||
            m.ConflictingTargetMods.Any(t => string.Equals(t.Path, m.TargetPath, StringComparison.OrdinalIgnoreCase)) ||
            m.ConflictTypes.Contains(ConflictType.TargetDowngrade) ||
            m.ConflictTypes.Contains(ConflictType.SourceDuplicateName);

        public string ReplaceTargetDescription
        {
            get
            {
                if (!CanReplaceTarget)
                {
                    return "Not applicable — no conflicting mod is currently installed in the target directory.";
                }

                if (IsBatchMode)
                {
                    int count = TargetMods.Count(CanModReplaceTarget);
                    return $"Delete conflicting target installation(s) first and install {count} selected mod(s).";
                }

                if (ConflictingTargetMods.Count > 0)
                {
                    var names = string.Join(", ", ConflictingTargetMods.Select(m => $"'{m.Name}' (v{m.PackageVersion})"));
                    return $"Delete {names} from the target directory first, then install '{Mod.Name}' (v{Mod.PackageVersion}).";
                }

                return $"Remove existing installation at '{Mod.ExistingInstalledPath}' and install '{Mod.Name}' (v{Mod.PackageVersion}).";
            }
        }

        public string KeepThisSkipOthersDescription
        {
            get
            {
                if (!CanKeepThisSkipOthers)
                {
                    return "Not applicable — no other mods in the source folder conflict with this selection.";
                }

                if (IsBatchMode)
                {
                    return $"Keep the {TargetMods.Count} selected mod(s) and mark their conflicting unselected source mod(s) as Skipped.";
                }

                var names = string.Join(", ", ConflictingSourceMods.Select(m => $"'{m.Name}' (v{m.PackageVersion})"));
                return $"Install '{Mod.Name}' (v{Mod.PackageVersion}) and mark {names} in the source folder as Skipped.";
            }
        }

        public string InstallAnywayDescription => CanInstallAnyway
            ? "Ignore the airport/ICAO overlap and move alongside the other mod(s) without deleting anything."
            : "Cannot keep both because another mod uses the exact same folder name — choose 'Replace' or 'Keep This & Skip Others' instead.";

        [ObservableProperty]
        private ConflictResolution _selectedResolution;

        [ObservableProperty]
        private bool _markAsPermanentAddonFix;

        public bool CanMarkAsAddonFix => CanInstallAnyway && _overrides != null;

        public bool IsSkipSelected
        {
            get => !MarkAsPermanentAddonFix && SelectedResolution == ConflictResolution.Skip;
            set { if (value) { MarkAsPermanentAddonFix = false; SelectedResolution = ConflictResolution.Skip; } }
        }

        public bool IsReplaceTargetSelected
        {
            get => !MarkAsPermanentAddonFix && SelectedResolution == ConflictResolution.ReplaceTarget;
            set { if (value) { MarkAsPermanentAddonFix = false; SelectedResolution = ConflictResolution.ReplaceTarget; } }
        }

        public bool IsKeepThisSkipOthersSelected
        {
            get => !MarkAsPermanentAddonFix && SelectedResolution == ConflictResolution.KeepThisSkipOthers;
            set { if (value) { MarkAsPermanentAddonFix = false; SelectedResolution = ConflictResolution.KeepThisSkipOthers; } }
        }

        public bool IsInstallAnywaySelected
        {
            get => !MarkAsPermanentAddonFix && SelectedResolution == ConflictResolution.InstallAnyway;
            set { if (value) { MarkAsPermanentAddonFix = false; SelectedResolution = ConflictResolution.InstallAnyway; } }
        }

        public bool IsMarkAsAddonFixSelected
        {
            get => MarkAsPermanentAddonFix;
            set
            {
                if (value)
                {
                    MarkAsPermanentAddonFix = true;
                    SelectedResolution = ConflictResolution.InstallAnyway;
                }
            }
        }

        public bool ModDeletedFromSource { get; private set; }

        partial void OnSelectedResolutionChanged(ConflictResolution value) => NotifyRadioFlags();
        partial void OnMarkAsPermanentAddonFixChanged(bool value) => NotifyRadioFlags();

        private void NotifyRadioFlags()
        {
            OnPropertyChanged(nameof(IsSkipSelected));
            OnPropertyChanged(nameof(IsReplaceTargetSelected));
            OnPropertyChanged(nameof(IsKeepThisSkipOthersSelected));
            OnPropertyChanged(nameof(IsInstallAnywaySelected));
            OnPropertyChanged(nameof(IsMarkAsAddonFixSelected));
        }

        public ConflictResolutionViewModel(
            Mod mod,
            IList<Mod> allSourceMods,
            Action? recheckConflicts = null,
            Func<Mod, bool>? deleteSourceModFunc = null,
            Services.OverrideManager? overrides = null)
            : this(new List<Mod> { mod }, allSourceMods, recheckConflicts, deleteSourceModFunc, overrides)
        {
        }

        public ConflictResolutionViewModel(
            IReadOnlyList<Mod> targetMods,
            IList<Mod> allSourceMods,
            Action? recheckConflicts = null,
            Func<Mod, bool>? deleteSourceModFunc = null,
            Services.OverrideManager? overrides = null)
        {
            if (targetMods == null || targetMods.Count == 0)
                throw new ArgumentException("At least one target mod is required.", nameof(targetMods));

            TargetMods = targetMods;
            _allSourceMods = allSourceMods;
            _recheckConflicts = recheckConflicts;
            _deleteSourceModFunc = deleteSourceModFunc;
            _overrides = overrides;

            var targetSet = new HashSet<Mod>(targetMods);
            ConflictingSourceMods = new ObservableCollection<Mod>(
                targetMods.SelectMany(m => m.ConflictingSourceMods).Where(m => !targetSet.Contains(m)).Distinct());
            ConflictingTargetMods = new ObservableCollection<Mod>(
                targetMods.SelectMany(m => m.ConflictingTargetMods).Distinct());

            SelectedResolution = Mod.Resolution switch
            {
                ConflictResolution.ReplaceTarget when CanReplaceTarget => ConflictResolution.ReplaceTarget,
                ConflictResolution.KeepThisSkipOthers when CanKeepThisSkipOthers => ConflictResolution.KeepThisSkipOthers,
                ConflictResolution.InstallAnyway when CanInstallAnyway => ConflictResolution.InstallAnyway,
                _ => ConflictResolution.Skip
            };
        }

        public void ApplyResolution()
        {
            if (MarkAsPermanentAddonFix && _overrides != null)
            {
                foreach (var targetMod in TargetMods)
                {
                    if (!HasModExactTargetPathCollision(targetMod))
                    {
                        _overrides.SetOverride(targetMod.Name, "ignore_icao_conflict", "true", autoSave: false);
                        targetMod.IgnoreIcaoConflict = true;
                        targetMod.Resolution = ConflictResolution.Unresolved;
                    }
                }
                _overrides.Save();
                _recheckConflicts?.Invoke();
                return;
            }

            var selectedSet = new HashSet<Mod>(TargetMods);

            foreach (var targetMod in TargetMods)
            {
                switch (SelectedResolution)
                {
                    case ConflictResolution.Skip:
                        targetMod.IsManuallySelectedVersion = false;
                        targetMod.Resolution = ConflictResolution.Skip;
                        break;

                    case ConflictResolution.ReplaceTarget:
                        if (!CanModReplaceTarget(targetMod)) continue;
                        PromoteInSourceIfNeeded(targetMod, selectedSet);
                        targetMod.Resolution = ConflictResolution.ReplaceTarget;
                        break;

                    case ConflictResolution.KeepThisSkipOthers:
                        if (targetMod.ConflictingSourceMods.Count == 0) continue;
                        PromoteInSourceIfNeeded(targetMod, selectedSet);
                        targetMod.Resolution = ConflictResolution.KeepThisSkipOthers;
                        break;

                    case ConflictResolution.InstallAnyway:
                        if (HasModExactTargetPathCollision(targetMod)) continue;
                        targetMod.Resolution = ConflictResolution.InstallAnyway;
                        break;

                    default:
                        targetMod.Resolution = ConflictResolution.Unresolved;
                        break;
                }
            }

            _recheckConflicts?.Invoke();

            foreach (var targetMod in TargetMods)
            {
                if (SelectedResolution == ConflictResolution.Skip)
                {
                    targetMod.Resolution = ConflictResolution.Skip;
                }
                else if (targetMod.IsConflict)
                {
                    if (SelectedResolution == ConflictResolution.ReplaceTarget && CanModReplaceTarget(targetMod))
                        targetMod.Resolution = ConflictResolution.ReplaceTarget;
                    else if (SelectedResolution == ConflictResolution.KeepThisSkipOthers && targetMod.ConflictingSourceMods.Count > 0)
                        targetMod.Resolution = ConflictResolution.KeepThisSkipOthers;
                    else if (SelectedResolution == ConflictResolution.InstallAnyway && !HasModExactTargetPathCollision(targetMod))
                        targetMod.Resolution = ConflictResolution.InstallAnyway;
                }
            }
        }

        private void PromoteInSourceIfNeeded(Mod targetMod, HashSet<Mod> selectedSet)
        {
            if (targetMod.ConflictTypes.Contains(ConflictType.SourceDuplicateName))
            {
                foreach (var sameName in _allSourceMods.Where(m => string.Equals(m.Name, targetMod.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    if (sameName == targetMod)
                    {
                        sameName.IsManuallySelectedVersion = true;
                    }
                    else if (!selectedSet.Contains(sameName))
                    {
                        sameName.IsManuallySelectedVersion = false;
                        sameName.Resolution = ConflictResolution.Skip;
                    }
                }
            }

            foreach (var other in targetMod.ConflictingSourceMods.ToList())
            {
                if (other != targetMod && !selectedSet.Contains(other))
                {
                    other.IsManuallySelectedVersion = false;
                    other.Resolution = ConflictResolution.Skip;
                }
            }
        }

        public bool DeleteThisModFromSource()
        {
            if (_deleteSourceModFunc == null) return false;
            bool deletedAny = false;
            foreach (var targetMod in TargetMods.ToList())
            {
                if (_deleteSourceModFunc(targetMod))
                {
                    deletedAny = true;
                }
            }
            if (deletedAny)
            {
                ModDeletedFromSource = true;
            }
            return deletedAny;
        }

        public bool DeleteOtherSourceMod(Mod? otherMod)
        {
            if (otherMod == null || _deleteSourceModFunc == null) return false;
            if (_deleteSourceModFunc(otherMod))
            {
                ConflictingSourceMods.Remove(otherMod);
                OnPropertyChanged(nameof(HasSourceConflicts));
                OnPropertyChanged(nameof(CanKeepThisSkipOthers));
                OnPropertyChanged(nameof(KeepThisSkipOthersDescription));
                return true;
            }
            return false;
        }

        [RelayCommand]
        public void OpenFolder(object? parameter)
        {
            string? path = parameter switch
            {
                Mod m => m.Path,
                string s => s,
                _ => Mod.Path
            };

            if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
            {
                Process.Start("explorer.exe", path);
            }
        }
    }
}
