using System;
using System.Collections.Generic;
using System.Linq;
using MsfsModOrganizer.Models;

namespace MsfsModOrganizer.Services
{
    public class ConflictDetector
    {
        private const string DuplicateSourceWarning = "A newer or duplicate version of this mod was found in the source directory and will take precedence.";
        private const string SameVersionWarning = "This mod shares the same version as the installed mod and will be overwritten.";

        private readonly IModDatabase? _db;

        public ConflictDetector(IModDatabase? db = null)
        {
            _db = db;
        }

        public (List<Mod> Mods, int ConflictCount) DetectConflicts(List<Mod> mods, List<Mod>? existingMods = null)
        {
            existingMods ??= new List<Mod>();
            int conflictCount = 0;

            var previousResolutions = new Dictionary<Mod, ConflictResolution>();
            foreach (var mod in mods)
            {
                previousResolutions[mod] = mod.Resolution;
                ResetModConflictState(mod);
            }

            // 0. Detect internal name conflicts (multiple versions in source directory)
            var nameMap = new Dictionary<string, List<Mod>>(StringComparer.OrdinalIgnoreCase);
            foreach (var mod in mods)
            {
                if (!nameMap.TryGetValue(mod.Name, out var list))
                {
                    list = new List<Mod>();
                    nameMap[mod.Name] = list;
                }
                list.Add(mod);
            }

            foreach (var kvp in nameMap)
            {
                var modList = kvp.Value;
                if (modList.Count > 1)
                {
                    // Sort by manual selection / KeepThisSkipOthers first, non-skipped before skipped, then version descending
                    modList.Sort((a, b) =>
                    {
                        bool aSelected = a.IsManuallySelectedVersion || previousResolutions[a] == ConflictResolution.KeepThisSkipOthers;
                        bool bSelected = b.IsManuallySelectedVersion || previousResolutions[b] == ConflictResolution.KeepThisSkipOthers;
                        if (aSelected != bSelected) return aSelected ? -1 : 1;

                        bool aSkipped = previousResolutions[a] == ConflictResolution.Skip;
                        bool bSkipped = previousResolutions[b] == ConflictResolution.Skip;
                        if (aSkipped != bSkipped) return aSkipped ? 1 : -1;

                        return b.VersionTuple.CompareTo(a.VersionTuple);
                    });

                    var latest = modList[0];

                    for (int i = 1; i < modList.Count; i++)
                    {
                        var older = modList[i];
                        if (!older.IsConflict)
                        {
                            older.IsConflict = true;
                            conflictCount++;
                        }
                        older.ConflictTypes.Add(ConflictType.SourceDuplicateName);
                        older.ConflictReason = $"Overridden by newer/duplicate version (v{latest.PackageVersion}) in source folder.";
                        if (!older.Warnings.Contains(DuplicateSourceWarning))
                        {
                            older.Warnings.Add(DuplicateSourceWarning);
                        }

                        foreach (var other in modList)
                        {
                            if (other != older)
                            {
                                AddUnique(older.ConflictingSourceMods, other);
                                AddUnique(older.ConflictingMods, other);
                            }
                        }
                    }
                }
            }

            var identMap = new Dictionary<string, List<Mod>>(StringComparer.OrdinalIgnoreCase);

            // Build map of incoming mods for internal conflicts
            foreach (var mod in mods)
            {
                if (mod.IsConflict || mod.IgnoreIcaoConflict) continue; // Skip overridden duplicates and scenery addons/fixes

                if (mod.AirportCodes != null && mod.AirportCodes.Count > 0)
                {
                    foreach (var code in mod.AirportCodes)
                    {
                        var ident = ResolveAirportIdent(code);
                        if (!identMap.TryGetValue(ident, out var list))
                        {
                            list = new List<Mod>();
                            identMap[ident] = list;
                        }
                        AddUnique(list, mod);
                    }
                }
            }

            // 1. Detect internal conflicts (amongst newly scanned mods)
            foreach (var kvp in identMap)
            {
                var modList = kvp.Value;
                if (modList.Count > 1)
                {
                    foreach (var mod in modList)
                    {
                        var otherNames = string.Join(", ", modList.Where(m => m != mod).Select(m => $"'{m.Name}'"));
                        if (!mod.IsConflict)
                        {
                            mod.IsConflict = true;
                            conflictCount++;
                        }
                        mod.ConflictTypes.Add(ConflictType.SourceIcaoCollision);
                        mod.ConflictReason = string.IsNullOrEmpty(mod.ConflictReason)
                            ? $"Internal conflict on {kvp.Key} with {otherNames} in source."
                            : $"{mod.ConflictReason} | Internal conflict on {kvp.Key} with {otherNames}.";

                        foreach (var other in modList)
                        {
                            if (other != mod)
                            {
                                AddUnique(mod.ConflictingSourceMods, other);
                                AddUnique(mod.ConflictingMods, other);
                            }
                        }
                    }
                }
            }

            // 2. Detect conflicts and updates against the Target Directory
            foreach (var incomingMod in mods)
            {
                foreach (var existingMod in existingMods)
                {
                    // Update, Same-Version & Downgrade Detection (Name collision, case-insensitive on Windows)
                    if (string.Equals(incomingMod.Name, existingMod.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        var incomingVer = incomingMod.VersionTuple;
                        var existingVer = existingMod.VersionTuple;

                        incomingMod.TargetVersion = existingMod.PackageVersion;
                        incomingMod.ExistingInstalledPath = existingMod.Path;
                        if (!string.IsNullOrEmpty(existingMod.Path) &&
                            !incomingMod.ExistingInstalledPaths.Any(p => string.Equals(p, existingMod.Path, StringComparison.OrdinalIgnoreCase)))
                        {
                            incomingMod.ExistingInstalledPaths.Add(existingMod.Path);
                        }

                        if (incomingVer > existingVer)
                        {
                            if (!incomingMod.ConflictTypes.Contains(ConflictType.SourceDuplicateName))
                            {
                                incomingMod.IsUpdate = true;
                                if (string.IsNullOrEmpty(incomingMod.ConflictReason))
                                {
                                    incomingMod.ConflictReason = $"Update Available: v{existingMod.PackageVersion} -> v{incomingMod.PackageVersion}";
                                }
                            }
                        }
                        else if (incomingVer == existingVer)
                        {
                            if (!incomingMod.ConflictTypes.Contains(ConflictType.SourceDuplicateName))
                            {
                                incomingMod.HasSameVersion = true;
                                if (string.IsNullOrEmpty(incomingMod.ConflictReason))
                                {
                                    incomingMod.ConflictReason = $"Overwriting identical version: v{existingMod.PackageVersion}";
                                }
                                if (!incomingMod.Warnings.Contains(SameVersionWarning))
                                {
                                    incomingMod.Warnings.Add(SameVersionWarning);
                                }
                            }
                        }
                        else
                        {
                            // Incoming version is strictly OLDER than installed
                            if (!incomingMod.IsConflict)
                            {
                                incomingMod.IsConflict = true;
                                conflictCount++;
                            }
                            incomingMod.ConflictTypes.Add(ConflictType.TargetDowngrade);
                            AddUnique(incomingMod.ConflictingTargetMods, existingMod);
                            AddUnique(incomingMod.ConflictingMods, existingMod);

                            var downgradeMsg = $"Downgrade collision: Target has newer version v{existingMod.PackageVersion}";
                            incomingMod.ConflictReason = string.IsNullOrEmpty(incomingMod.ConflictReason)
                                ? downgradeMsg
                                : $"{incomingMod.ConflictReason} | {downgradeMsg}";
                        }
                        continue; // No need to check ICAO if the folder name is identical
                    }

                    // Scenery ICAO collision detection (Different folder names, same airport)
                    // Ignored when either mod is marked as a scenery addon / enhancement / fix
                    if (!incomingMod.IgnoreIcaoConflict &&
                        !existingMod.IgnoreIcaoConflict &&
                        incomingMod.AirportCodes != null &&
                        existingMod.AirportCodes != null)
                    {
                        string? matchedIcao = null;
                        foreach (var code in incomingMod.AirportCodes)
                        {
                            var incomingIdent = ResolveAirportIdent(code);

                            foreach (var existingCode in existingMod.AirportCodes)
                            {
                                var existingIdent = ResolveAirportIdent(existingCode);
                                if (string.Equals(incomingIdent, existingIdent, StringComparison.OrdinalIgnoreCase))
                                {
                                    matchedIcao = incomingIdent;
                                    break;
                                }
                            }
                            if (matchedIcao != null) break;
                        }

                        if (matchedIcao != null && !incomingMod.IsUpdate && !incomingMod.HasSameVersion)
                        {
                            if (!incomingMod.IsConflict)
                            {
                                incomingMod.IsConflict = true;
                                conflictCount++;
                            }
                            incomingMod.ConflictTypes.Add(ConflictType.TargetIcaoCollision);
                            AddUnique(incomingMod.ConflictingTargetMods, existingMod);
                            AddUnique(incomingMod.ConflictingMods, existingMod);

                            var targetCollisionMsg = $"Conflicts on {matchedIcao} with '{existingMod.Name}' (v{existingMod.PackageVersion}) in target directory.";
                            if (string.IsNullOrEmpty(incomingMod.ConflictReason))
                            {
                                incomingMod.ConflictReason = targetCollisionMsg;
                            }
                            else if (!incomingMod.ConflictReason.Contains(existingMod.Name, StringComparison.OrdinalIgnoreCase))
                            {
                                incomingMod.ConflictReason = $"{incomingMod.ConflictReason} | {targetCollisionMsg}";
                            }
                        }
                    }
                }
            }

            // 3. Restore previously chosen user resolutions if still applicable
            foreach (var mod in mods)
            {
                var prev = previousResolutions[mod];
                if (prev == ConflictResolution.Skip)
                {
                    mod.Resolution = ConflictResolution.Skip;
                }
                else if (mod.IsConflict)
                {
                    if (prev == ConflictResolution.ReplaceTarget &&
                        (mod.ConflictingTargetMods.Count > 0 || !string.IsNullOrEmpty(mod.ExistingInstalledPath)))
                    {
                        mod.Resolution = ConflictResolution.ReplaceTarget;
                    }
                    else if (prev == ConflictResolution.InstallAnyway)
                    {
                        mod.Resolution = ConflictResolution.InstallAnyway;
                    }
                    else if (prev == ConflictResolution.KeepThisSkipOthers && mod.ConflictingSourceMods.Count > 0)
                    {
                        mod.Resolution = ConflictResolution.KeepThisSkipOthers;
                    }
                    else
                    {
                        mod.Resolution = ConflictResolution.Unresolved;
                    }
                }
                else
                {
                    mod.Resolution = ConflictResolution.Unresolved;
                }
            }

            AssignConnectedConflictGroups(mods);

            return (mods, conflictCount);
        }

        private void AssignConnectedConflictGroups(List<Mod> mods)
        {
            var conflicted = mods.Where(m => m.IsConflict).ToList();
            if (conflicted.Count == 0) return;

            var conflictedSet = new HashSet<Mod>(conflicted);
            var adjacency = conflicted.ToDictionary(m => m, _ => new HashSet<Mod>());

            void Connect(Mod a, Mod b)
            {
                if (a == b || !conflictedSet.Contains(a) || !conflictedSet.Contains(b)) return;
                adjacency[a].Add(b);
                adjacency[b].Add(a);
            }

            // 1. Direct links via ConflictingSourceMods / ConflictingMods
            foreach (var m in conflicted)
            {
                foreach (var other in m.ConflictingSourceMods) Connect(m, other);
                foreach (var other in m.ConflictingMods) Connect(m, other);
            }

            // 2. Transitive links via shared Target mod or shared Airport Ident or same Name
            var byIdent = new Dictionary<string, List<Mod>>(StringComparer.OrdinalIgnoreCase);
            var byName = new Dictionary<string, List<Mod>>(StringComparer.OrdinalIgnoreCase);
            var byTargetPath = new Dictionary<string, List<Mod>>(StringComparer.OrdinalIgnoreCase);

            foreach (var m in conflicted)
            {
                if (!byName.TryGetValue(m.Name, out var nameList))
                    byName[m.Name] = nameList = new List<Mod>();
                nameList.Add(m);

                if (!m.IgnoreIcaoConflict && m.AirportCodes != null)
                {
                    foreach (var code in m.AirportCodes)
                    {
                        var ident = ResolveAirportIdent(code);
                        if (!byIdent.TryGetValue(ident, out var identList))
                            byIdent[ident] = identList = new List<Mod>();
                        identList.Add(m);
                    }
                }

                foreach (var targetMod in m.ConflictingTargetMods)
                {
                    if (!string.IsNullOrEmpty(targetMod.Path))
                    {
                        if (!byTargetPath.TryGetValue(targetMod.Path, out var tList))
                            byTargetPath[targetMod.Path] = tList = new List<Mod>();
                        tList.Add(m);
                    }
                }
            }

            foreach (var group in byName.Values.Concat(byIdent.Values).Concat(byTargetPath.Values))
            {
                for (int i = 1; i < group.Count; i++)
                {
                    Connect(group[0], group[i]);
                }
            }

            // 3. Extract connected components via BFS and assign a deterministic ConflictGroupKey
            var visited = new HashSet<Mod>();
            foreach (var start in conflicted)
            {
                if (!visited.Add(start)) continue;

                var component = new List<Mod>();
                var queue = new Queue<Mod>();
                queue.Enqueue(start);

                while (queue.Count > 0)
                {
                    var cur = queue.Dequeue();
                    component.Add(cur);
                    foreach (var next in adjacency[cur])
                    {
                        if (visited.Add(next))
                        {
                            queue.Enqueue(next);
                        }
                    }
                }

                var involvedCodes = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var member in component)
                {
                    if (!member.IgnoreIcaoConflict && member.AirportCodes != null)
                    {
                        foreach (var c in member.AirportCodes)
                        {
                            var ident = ResolveAirportIdent(c);
                            if (!string.IsNullOrWhiteSpace(ident)) involvedCodes.Add(ident.ToUpperInvariant());
                        }
                    }
                    foreach (var targetMember in member.ConflictingTargetMods)
                    {
                        if (!targetMember.IgnoreIcaoConflict && targetMember.AirportCodes != null)
                        {
                            foreach (var c in targetMember.AirportCodes)
                            {
                                var ident = ResolveAirportIdent(c);
                                if (!string.IsNullOrWhiteSpace(ident)) involvedCodes.Add(ident.ToUpperInvariant());
                            }
                        }
                    }
                }

                string groupKey;
                if (involvedCodes.Count > 0)
                {
                    var topCodes = involvedCodes.Take(4).ToList();
                    groupKey = string.Join(" / ", topCodes);
                    if (involvedCodes.Count > 4)
                    {
                        groupKey += $" (+{involvedCodes.Count - 4})";
                    }
                }
                else
                {
                    groupKey = component.Select(m => m.Name.ToUpperInvariant()).OrderBy(n => n, StringComparer.Ordinal).First();
                }

                foreach (var member in component)
                {
                    member.ConflictGroupKey = groupKey;
                }
            }
        }

        private string ResolveAirportIdent(string code)
        {
            if (_db != null)
            {
                var airport = _db.FindAirport(code);
                if (airport != null && !string.IsNullOrEmpty(airport.Ident))
                {
                    return airport.Ident;
                }
            }
            return code;
        }

        private static void ResetModConflictState(Mod mod)
        {
            mod.IsConflict = false;
            mod.ConflictReason = string.Empty;
            mod.ConflictGroupKey = string.Empty;
            mod.IsUpdate = false;
            mod.HasSameVersion = false;
            mod.TargetVersion = string.Empty;
            mod.ExistingInstalledPath = string.Empty;
            mod.ExistingInstalledPaths.Clear();
            mod.ConflictTypes.Clear();
            mod.ConflictingMods.Clear();
            mod.ConflictingSourceMods.Clear();
            mod.ConflictingTargetMods.Clear();
            mod.Warnings.Remove(DuplicateSourceWarning);
            mod.Warnings.Remove(SameVersionWarning);
        }

        private static void AddUnique(List<Mod> list, Mod item)
        {
            if (!list.Contains(item))
            {
                list.Add(item);
            }
        }
    }
}
