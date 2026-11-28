using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Data;
using System.Windows.Forms;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MsfsModOrganizer.Models;
using MsfsModOrganizer.Services;

namespace MsfsModOrganizer.ViewModels
{
    public partial class MainViewModel : ObservableObject
    {
        private ModOrganizer? _organizer;
        private readonly DatabaseDownloader _downloader;
        private IModDatabase? _db;
        private readonly SettingsManager _settings;
        private CancellationTokenSource? _operationCts;

        public AppSettings Settings => _settings.Current;

        public void SaveSettings() => _settings.Save();

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsInstallSection))]
        [NotifyPropertyChangedFor(nameof(IsLibrarySection))]
        [NotifyPropertyChangedFor(nameof(IsWorldExplorerSection))]
        [NotifyPropertyChangedFor(nameof(IsStorageSection))]
        [NotifyPropertyChangedFor(nameof(IsHistorySection))]
        private int _activeSectionIndex = 0;

        public bool IsInstallSection => ActiveSectionIndex == 0;
        public bool IsLibrarySection => ActiveSectionIndex == 1;
        public bool IsWorldExplorerSection => ActiveSectionIndex == 2;
        public bool IsStorageSection => ActiveSectionIndex == 3;
        public bool IsHistorySection => ActiveSectionIndex == 4;

        public InstalledModsViewModel Library { get; }

        [ObservableProperty]
        private BulkObservableCollection<Mod> _mods = new();

        [ObservableProperty]
        private string _logOutput = "HangarSort ready.\n";

        [ObservableProperty]
        private string _latestActivityMessage = "Ready — select your folders or click Scan & Analyze to begin.";

        [ObservableProperty]
        private bool _isLogExpanded = false;

        [ObservableProperty]
        private string _sourceDirectory = "";

        [ObservableProperty]
        private string _targetDirectory = "";

        [ObservableProperty]
        private string _communityDirectory = "";

        [ObservableProperty]
        private string _searchQuery = "";

        [ObservableProperty]
        private string _categoryFilter = "All";

        [ObservableProperty]
        private string _simVersionFilter = "All";

        [ObservableProperty]
        private string _groupByMode = "None";

        public bool GroupConflicts
        {
            get => string.Equals(GroupByMode, "Conflicts", StringComparison.OrdinalIgnoreCase);
            set
            {
                if (value)
                {
                    GroupByMode = "Conflicts";
                }
                else if (string.Equals(GroupByMode, "Conflicts", StringComparison.OrdinalIgnoreCase))
                {
                    GroupByMode = "None";
                }
            }
        }

        [ObservableProperty]
        private string _statsText = "No mods scanned.";

        // Structured Stat Tile Counters
        [ObservableProperty]
        private int _totalCount;

        [ObservableProperty]
        private int _readyCount;

        [ObservableProperty]
        private int _updatesCount;

        [ObservableProperty]
        private int _conflictsCount;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasInstalledModsCount))]
        [NotifyPropertyChangedFor(nameof(OpenInstalledButtonText))]
        private int _installedTargetCount;

        [ObservableProperty]
        private string _emptyStateTitle = "Ready to Organize Your MSFS Addons";

        [ObservableProperty]
        private string _emptyStateSubtitle = "Click 'Scan & Analyze' on the left to check your Source folder for new downloads, or click 'Manage Installed Mods' to browse your Target folder.";

        public bool HasInstalledModsCount => InstalledTargetCount > 0;
        public string OpenInstalledButtonText => InstalledTargetCount > 0
            ? $"Browse Installed Addons ({InstalledTargetCount})"
            : "Manage Installed Mods";

        // Friendly Progress State
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsNotBusy))]
        [NotifyPropertyChangedFor(nameof(CanOrganizeSelected))]
        [NotifyPropertyChangedFor(nameof(CanUndoLastMove))]
        [NotifyPropertyChangedFor(nameof(IsEmptyState))]
        private bool _isBusy = false;

        [ObservableProperty]
        private string _currentOperationTitle = "";

        [ObservableProperty]
        private string _currentOperationDetail = "";

        [ObservableProperty]
        private int _progressPercent = 0;

        [ObservableProperty]
        private bool _isProgressIndeterminate = false;

        public bool IsNotBusy => !IsBusy;
        public bool IsEmptyState => !IsBusy && Mods.Count == 0;
        public bool CanUndoLastMove => IsNotBusy && (_organizer?.CanUndoLastMove ?? false);

        // Selected Mod Inspector
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasInspectorMod))]
        [NotifyPropertyChangedFor(nameof(CanOpenSelectedManual))]
        private Mod? _selectedInspectorMod;

        public bool HasInspectorMod => SelectedInspectorMod != null;
        public bool CanOpenSelectedManual => _selectedMods.Any(m => m.HasCompanionFiles);

        private readonly List<Mod> _selectedMods = new();
        public IReadOnlyList<Mod> SelectedMods => _selectedMods;
        public int SelectedModsCount => _selectedMods.Count;
        public bool HasSelectedMods => _selectedMods.Count > 0;
        public bool CanOrganizeSelected => IsNotBusy && _selectedMods.Count > 0;
        public string OrganizeSelectedButtonText => _selectedMods.Count > 0
            ? $"Move / Update Selected ({_selectedMods.Count})"
            : "Move / Update Selected";

        private readonly ICollectionView _filteredModsView;
        public ICollectionView FilteredMods => _filteredModsView;

        private readonly Queue<string> _logLines = new();
        private readonly object _logLock = new();
        private bool _logFlushPending = false;
        private const int MaxLogLines = 500;

        public MainViewModel()
            : this(new SettingsManager(), null, null, autoInitializeDatabase: true)
        {
        }

        public MainViewModel(SettingsManager settings, IModDatabase? db, ModOrganizer? organizer, bool autoInitializeDatabase = false)
        {
            _settings = settings;
            _db = db;
            _organizer = organizer;
            SourceDirectory = _settings.Current.SourcePath;
            TargetDirectory = _settings.Current.TargetPath;
            CommunityDirectory = _settings.Current.CommunityPath;

            Library = new InstalledModsViewModel(TargetDirectory, _db, _organizer, _settings, autoLoad: false);

            Mods.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsEmptyState));

            _filteredModsView = CollectionViewSource.GetDefaultView(Mods);
            _filteredModsView.Filter = FilterMod;
            _filteredModsView.SortDescriptions.Add(new SortDescription(nameof(Mod.IsUnresolvedConflict), ListSortDirection.Descending));
            _filteredModsView.SortDescriptions.Add(new SortDescription(nameof(Mod.ConflictGroupKey), ListSortDirection.Ascending));
            _filteredModsView.SortDescriptions.Add(new SortDescription(nameof(Mod.IsConflictResolved), ListSortDirection.Descending));
            _filteredModsView.SortDescriptions.Add(new SortDescription(nameof(Mod.IsUpdate), ListSortDirection.Descending));
            _filteredModsView.SortDescriptions.Add(new SortDescription(nameof(Mod.HasSameVersion), ListSortDirection.Descending));
            _filteredModsView.SortDescriptions.Add(new SortDescription(nameof(Mod.IsSkipped), ListSortDirection.Ascending));
            _filteredModsView.SortDescriptions.Add(new SortDescription(nameof(Mod.Name), ListSortDirection.Ascending));

            _downloader = new DatabaseDownloader();
            if (autoInitializeDatabase)
            {
                if (string.IsNullOrWhiteSpace(_settings.Current.MsfsLaunchPath))
                {
                    var detected = MsfsLauncher.DetectInstallations();
                    if (detected.Count > 0)
                    {
                        _settings.Current.MsfsLaunchPath = detected[0].LaunchTarget;
                        _settings.Save();
                    }
                }

                if (string.IsNullOrWhiteSpace(_settings.Current.CommunityPath))
                {
                    var detectedCommunities = CommunityLinker.DetectCommunityFolders();
                    var match = detectedCommunities.FirstOrDefault(c =>
                        !string.Equals(c.CommunityPath.TrimEnd('\\', '/'), TargetDirectory.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase));
                    if (match != null)
                    {
                        _settings.Current.CommunityPath = match.CommunityPath;
                        CommunityDirectory = match.CommunityPath;
                        _settings.Save();
                    }
                }

                InitializeAsync();
            }
        }

        partial void OnSearchQueryChanged(string value) => _filteredModsView.Refresh();
        partial void OnCategoryFilterChanged(string value) => _filteredModsView.Refresh();
        partial void OnSimVersionFilterChanged(string value) => _filteredModsView.Refresh();

        partial void OnGroupByModeChanged(string value)
        {
            OnPropertyChanged(nameof(GroupConflicts));
            ApplyGrouping();
        }

        private void ApplyGrouping()
        {
            using (_filteredModsView.DeferRefresh())
            {
                _filteredModsView.GroupDescriptions.Clear();
                _filteredModsView.SortDescriptions.Clear();

                if (string.Equals(GroupByMode, "Type", StringComparison.OrdinalIgnoreCase))
                {
                    _filteredModsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(Mod.DisplayCategory)));
                    _filteredModsView.SortDescriptions.Add(new SortDescription(nameof(Mod.DisplayCategory), ListSortDirection.Ascending));
                }
                else if (string.Equals(GroupByMode, "Conflicts", StringComparison.OrdinalIgnoreCase))
                {
                    _filteredModsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(Mod.ConflictGroupHeader)));
                }

                _filteredModsView.SortDescriptions.Add(new SortDescription(nameof(Mod.IsUnresolvedConflict), ListSortDirection.Descending));
                _filteredModsView.SortDescriptions.Add(new SortDescription(nameof(Mod.ConflictGroupKey), ListSortDirection.Ascending));
                _filteredModsView.SortDescriptions.Add(new SortDescription(nameof(Mod.IsConflictResolved), ListSortDirection.Descending));
                _filteredModsView.SortDescriptions.Add(new SortDescription(nameof(Mod.IsUpdate), ListSortDirection.Descending));
                _filteredModsView.SortDescriptions.Add(new SortDescription(nameof(Mod.HasSameVersion), ListSortDirection.Descending));
                _filteredModsView.SortDescriptions.Add(new SortDescription(nameof(Mod.IsSkipped), ListSortDirection.Ascending));
                _filteredModsView.SortDescriptions.Add(new SortDescription(nameof(Mod.Name), ListSortDirection.Ascending));
            }
        }

        public void UpdateSelectedMods(System.Collections.IList? selectedItems)
        {
            _selectedMods.Clear();
            if (selectedItems != null)
            {
                foreach (var item in selectedItems)
                {
                    if (item is Mod mod) _selectedMods.Add(mod);
                }
            }

            SelectedInspectorMod = _selectedMods.FirstOrDefault();

            OnPropertyChanged(nameof(SelectedMods));
            OnPropertyChanged(nameof(SelectedModsCount));
            OnPropertyChanged(nameof(HasSelectedMods));
            OnPropertyChanged(nameof(CanOrganizeSelected));
            OnPropertyChanged(nameof(CanOpenSelectedManual));
            OnPropertyChanged(nameof(OrganizeSelectedButtonText));
        }

        private List<Mod> ResolveSelectedMods(object? parameter)
        {
            if (parameter is Mod singleMod)
            {
                return new List<Mod> { singleMod };
            }

            if (parameter is System.Collections.IList list && list.Count > 0)
            {
                var fromList = list.OfType<Mod>().ToList();
                if (_selectedMods.Count > fromList.Count)
                {
                    return _selectedMods.ToList();
                }
                return fromList;
            }

            return _selectedMods.ToList();
        }

        public void ReCheckConflicts(IList<Mod> currentMods, string targetBasePath)
        {
            _organizer?.ReCheckConflicts(currentMods, targetBasePath);
        }

        private bool FilterMod(object obj)
        {
            if (obj is not Mod mod) return false;

            if (SimVersionFilter != "All" && !string.Equals(mod.SimVersion, SimVersionFilter, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (CategoryFilter != "All")
            {
                if (CategoryFilter == "Conflicts") return mod.IsConflict && MatchesSearch(mod);
                if (CategoryFilter == "Unresolved") return mod.IsUnresolvedConflict && MatchesSearch(mod);
                if (CategoryFilter == "Skipped") return mod.IsSkipped && MatchesSearch(mod);
                if (CategoryFilter == "Warnings") return mod.HasWarnings && MatchesSearch(mod);
                if (CategoryFilter == "Updates") return mod.IsUpdate && MatchesSearch(mod);

                if (mod.Category != CategoryFilter.ToLowerInvariant()) return false;
            }

            return MatchesSearch(mod);
        }

        private bool MatchesSearch(Mod mod)
        {
            if (string.IsNullOrWhiteSpace(SearchQuery)) return true;

            var query = SearchQuery.ToLowerInvariant();
            return mod.Name.ToLowerInvariant().Contains(query) ||
                   mod.Title.ToLowerInvariant().Contains(query) ||
                   mod.Creator.ToLowerInvariant().Contains(query) ||
                   mod.Category.ToLowerInvariant().Contains(query) ||
                   mod.StatusSummary.ToLowerInvariant().Contains(query) ||
                   mod.AirportCodes.Any(c => c.ToLowerInvariant().Contains(query));
        }

        private void UpdateStats()
        {
            TotalCount = Mods.Count;
            ReadyCount = Mods.Count(m => m.CanMove);
            UpdatesCount = Mods.Count(m => m.IsUpdate && !m.IsSkipped);
            ConflictsCount = Mods.Count(m => m.IsUnresolvedConflict);
            OnPropertyChanged(nameof(CanUndoLastMove));

            if (Mods.Count == 0)
            {
                StatsText = "No mods scanned.";
                return;
            }

            int resolved = Mods.Count(m => m.IsConflictResolved);
            int skipped = Mods.Count(m => m.IsSkipped);
            StatsText = $"Total: {TotalCount} | Ready: {ReadyCount} | Unresolved: {ConflictsCount} | Resolved: {resolved} | Skipped: {skipped}";
        }

        private void BeginOperation(string title, string detail, bool indeterminate = true)
        {
            _operationCts?.Dispose();
            _operationCts = new CancellationTokenSource();
            CurrentOperationTitle = title;
            CurrentOperationDetail = detail;
            ProgressPercent = 0;
            IsProgressIndeterminate = indeterminate;
            IsBusy = true;
        }

        private void ReportRichProgress(OperationProgress p)
        {
            if (System.Windows.Application.Current != null)
            {
                System.Windows.Application.Current.Dispatcher.BeginInvoke(new Action(() =>
                {
                    CurrentOperationTitle = p.Stage;
                    CurrentOperationDetail = p.Detail;
                    ProgressPercent = Math.Clamp(p.Percent, 0, 100);
                    IsProgressIndeterminate = p.IsIndeterminate;
                }));
            }
            else
            {
                CurrentOperationTitle = p.Stage;
                CurrentOperationDetail = p.Detail;
                ProgressPercent = Math.Clamp(p.Percent, 0, 100);
                IsProgressIndeterminate = p.IsIndeterminate;
            }
        }

        private void EndOperation(string? summaryMessage = null)
        {
            IsBusy = false;
            IsProgressIndeterminate = false;
            OnPropertyChanged(nameof(CanUndoLastMove));
            if (!string.IsNullOrWhiteSpace(summaryMessage))
            {
                SetActivity(summaryMessage);
            }
        }

        [RelayCommand]
        public void CancelOperation()
        {
            if (_operationCts != null && !_operationCts.IsCancellationRequested)
            {
                CurrentOperationDetail = "Cancelling current operation...";
                _operationCts.Cancel();
                Log("Cancellation requested by user.");
            }
        }

        private void SetActivity(string friendlyMessage)
        {
            LatestActivityMessage = friendlyMessage;
            Log(friendlyMessage);
        }

        private async void InitializeAsync()
        {
            BeginOperation("Loading Airport Database", "Preparing world airport & region data...", indeterminate: true);
            try
            {
                var progress = new Progress<string>(msg =>
                {
                    CurrentOperationDetail = msg;
                    Log(msg);
                });
                var paths = await Task.Run(() => _downloader.EnsureDatabasesAsync(false, progress));
                _db = await Task.Run(() => new ModDatabase(paths["airports"], paths["countries"], paths["regions"]));
                _organizer = new ModOrganizer(_db, new FileSystem(), Settings, () => SaveSettings());

                // Pre-load the unified Library & World Explorer view from the fast persistent cache!
                if (!string.IsNullOrWhiteSpace(TargetDirectory) && Directory.Exists(TargetDirectory))
                {
                    CurrentOperationDetail = "Loading installed addons library...";
                    await Library.RebindAndLoadAsync(TargetDirectory, _db, _organizer, forceFullRescan: false);
                    InstalledTargetCount = Library.InstalledMods.Count;
                }

                EndOperation(InstalledTargetCount > 0
                    ? $"Ready — {InstalledTargetCount} installed addon(s) loaded in My Library."
                    : "Ready — airport database loaded.");
            }
            catch (Exception ex)
            {
                EndOperation($"Database error: {ex.Message}");
            }
        }

        public void Log(string message)
        {
            var entry = $"{DateTime.Now:HH:mm:ss} - {message}";
            lock (_logLock)
            {
                _logLines.Enqueue(entry);
                while (_logLines.Count > MaxLogLines)
                {
                    _logLines.Dequeue();
                }

                if (System.Windows.Application.Current != null)
                {
                    if (!_logFlushPending)
                    {
                        _logFlushPending = true;
                        System.Windows.Application.Current.Dispatcher.BeginInvoke(new Action(FlushLogsToUi));
                    }
                    return;
                }

                LogOutput = string.Join("\n", _logLines) + "\n";
            }
        }

        private void FlushLogsToUi()
        {
            string snapshot;
            lock (_logLock)
            {
                _logFlushPending = false;
                snapshot = _logLines.Count > 0 ? string.Join("\n", _logLines) + "\n" : string.Empty;
            }
            LogOutput = snapshot;
        }

        [RelayCommand]
        public void ClearLog()
        {
            lock (_logLock)
            {
                _logLines.Clear();
                _logFlushPending = false;
            }
            LogOutput = string.Empty;
        }

        [RelayCommand]
        public void SelectSourceDirectory()
        {
            using var dialog = new FolderBrowserDialog
            {
                Description = "Select Source Directory containing MSFS Mods & Archives",
                SelectedPath = string.IsNullOrEmpty(SourceDirectory)
                    ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
                    : SourceDirectory
            };

            if (dialog.ShowDialog() == DialogResult.OK)
            {
                SourceDirectory = dialog.SelectedPath;
                _settings.Current.SourcePath = SourceDirectory;

                if (string.IsNullOrEmpty(TargetDirectory))
                {
                    TargetDirectory = Path.Combine(Path.GetDirectoryName(SourceDirectory) ?? "", "OrganizedMods");
                    _settings.Current.TargetPath = TargetDirectory;
                }

                SaveSettings();
                SetActivity($"Source folder set to '{SourceDirectory}'.");
            }
        }

        [RelayCommand]
        public void SelectTargetDirectory()
        {
            using var dialog = new FolderBrowserDialog
            {
                Description = "Select Target Directory (Organized Addons / Community Folder)",
                SelectedPath = string.IsNullOrEmpty(TargetDirectory)
                    ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
                    : TargetDirectory
            };

            if (dialog.ShowDialog() == DialogResult.OK)
            {
                TargetDirectory = dialog.SelectedPath;
                _settings.Current.TargetPath = TargetDirectory;
                SaveSettings();
                SetActivity($"Target folder set to '{TargetDirectory}'.");
                _ = RefreshLibraryInPlaceAsync();
            }
        }

        [RelayCommand]
        public void SelectCommunityDirectory()
        {
            using var dialog = new FolderBrowserDialog
            {
                Description = "Select MSFS Community Folder (for Addon Symlinks / Junctions)",
                SelectedPath = string.IsNullOrEmpty(CommunityDirectory)
                    ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
                    : CommunityDirectory
            };

            if (dialog.ShowDialog() == DialogResult.OK)
            {
                CommunityDirectory = dialog.SelectedPath;
                _settings.Current.CommunityPath = CommunityDirectory;
                SaveSettings();
                SetActivity($"MSFS Community folder set to '{CommunityDirectory}'.");
                _ = RefreshLibraryInPlaceAsync();
            }
        }

        [RelayCommand]
        public async Task ScanDirectoryAsync()
        {
            if (_organizer == null || _db == null)
            {
                SetActivity("Database is still loading — please wait a moment.");
                return;
            }

            if (string.IsNullOrEmpty(SourceDirectory) || string.IsNullOrEmpty(TargetDirectory))
            {
                SetActivity("Please choose both your Source and Target folders first.");
                System.Windows.MessageBox.Show(
                    "Please choose both a Source Folder and a Target Folder on the left panel before scanning.",
                    "Folders Required",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Information);
                return;
            }

            BeginOperation("Scanning Source Folder", "Checking for mod packages and compressed archives...", indeterminate: true);
            var token = _operationCts!.Token;
            Mods.Clear();
            UpdateSelectedMods(null);

            try
            {
                var preScanned = await Task.Run(() => _organizer.PreScanSource(SourceDirectory), token);
                bool extractArchives = false;
                if (preScanned.ArchivesFound.Count > 0)
                {
                    var result = System.Windows.MessageBox.Show(
                        $"Found {preScanned.ArchivesFound.Count} archive(s) (.zip / .rar / .7z) in your source folder.\n\nExtract and analyze them now?",
                        "Addon Archives Found",
                        System.Windows.MessageBoxButton.YesNo,
                        System.Windows.MessageBoxImage.Question);
                    extractArchives = (result == System.Windows.MessageBoxResult.Yes);
                }

                Func<string, string?> passwordProvider = (archivePath) =>
                {
                    string? password = null;
                    System.Windows.Application.Current.Dispatcher.Invoke(() =>
                    {
                        var dialog = new PasswordPromptWindow(Path.GetFileName(archivePath))
                        {
                            Owner = System.Windows.Application.Current.MainWindow
                        };
                        if (dialog.ShowDialog() == true)
                        {
                            password = dialog.Password;
                        }
                    });
                    return password;
                };

                var analyzedMods = await Task.Run(() =>
                {
                    return _organizer.ScanAndAnalyze(
                        SourceDirectory,
                        TargetDirectory,
                        (i, total, name) =>
                        {
                            if (name.StartsWith("Extracting", StringComparison.Ordinal) ||
                                name.StartsWith("[Archive", StringComparison.Ordinal) ||
                                name.StartsWith("Skipping", StringComparison.Ordinal))
                            {
                                Log(name);
                            }
                        },
                        extractArchives: extractArchives,
                        passwordProvider: passwordProvider,
                        preScanned: preScanned,
                        richProgress: ReportRichProgress,
                        cancellationToken: token);
                }, token);

                Mods.ReplaceAll(analyzedMods);

                if (!string.IsNullOrWhiteSpace(TargetDirectory) && Directory.Exists(TargetDirectory))
                {
                    InstalledTargetCount = await Task.Run(() =>
                        _organizer.InstalledCache.GetInstalledMods(TargetDirectory, _db, _organizer.Overrides).Count);
                }

                UpdateStats();
                if (TotalCount == 0)
                {
                    EmptyStateTitle = "No New Addons Found in Source Folder";
                    EmptyStateSubtitle = InstalledTargetCount > 0
                        ? $"'{SourceDirectory}' currently has no new mod packages or archives waiting to be moved.\nYour {InstalledTargetCount} existing addons in '{Path.GetFileName(TargetDirectory)}' are already installed — click below to browse or manage them."
                        : $"'{SourceDirectory}' currently has no mod packages (with manifest.json) or .zip/.rar/.7z archives.";
                    EndOperation($"Source folder '{Path.GetFileName(SourceDirectory)}' has 0 new mods ({InstalledTargetCount} already installed in Target).");
                }
                else
                {
                    EndOperation($"Scan complete — {TotalCount} new mod(s) in Source ({ReadyCount} ready, {UpdatesCount} update(s), {ConflictsCount} conflict(s)).");
                }
            }
            catch (OperationCanceledException)
            {
                UpdateStats();
                EndOperation("Scan cancelled.");
            }
            catch (Exception ex)
            {
                UpdateStats();
                EndOperation($"Scan failed: {ex.Message}");
            }
        }

        [RelayCommand]
        public async Task OrganizeModsAsync()
        {
            if (_organizer == null || Mods.Count == 0)
            {
                SetActivity("No scanned mods available to organize.");
                return;
            }

            int readyCount = Mods.Count(m => m.CanMove);
            int unresolvedCount = Mods.Count(m => m.IsUnresolvedConflict);
            int skippedCount = Mods.Count(m => m.IsSkipped);
            int replaceCount = Mods.Count(m => m.CanMove && m.Resolution == ConflictResolution.ReplaceTarget);

            if (readyCount == 0)
            {
                var msg = unresolvedCount > 0
                    ? $"No mods are ready to move. {unresolvedCount} mod(s) have unresolved conflicts — click 'RESOLVE...' on a conflicted mod to choose what to do."
                    : "No mods are ready to move (remaining mods are marked as Skip).";
                SetActivity(msg);
                System.Windows.MessageBox.Show(msg, "Nothing Ready to Move", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
                return;
            }

            var summaryLines = new List<string>
            {
                $"Move & organize {readyCount} mod(s) into your target folder?"
            };
            if (replaceCount > 0) summaryLines.Add($"• {replaceCount} conflicting target mod(s) will be replaced.");
            if (unresolvedCount > 0 || skippedCount > 0) summaryLines.Add($"• {unresolvedCount} unresolved and {skippedCount} skipped mod(s) will stay in Source.");

            if (System.Windows.MessageBox.Show(
                string.Join("\n", summaryLines),
                "Confirm Organize & Move",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes)
            {
                return;
            }

            BeginOperation("Organizing & Moving Mods", $"Moving {readyCount} mod(s)...", indeterminate: false);
            var token = _operationCts!.Token;

            try
            {
                var allModsSnapshot = Mods.ToList();
                var moved = await Task.Run(() =>
                {
                    return _organizer.ExecuteMove(
                        allModsSnapshot,
                        SourceDirectory,
                        dryRun: false,
                        msg => Log(msg),
                        targetBasePath: TargetDirectory,
                        richProgress: ReportRichProgress,
                        cancellationToken: token);
                }, token);

                foreach (var m in allModsSnapshot.Where(m => string.IsNullOrEmpty(m.Path) || !Directory.Exists(m.Path)).ToList())
                {
                    Mods.Remove(m);
                }

                await Task.Run(() => _organizer.ReCheckConflicts(Mods.ToList(), TargetDirectory));
                await RefreshLibraryInPlaceAsync();
                UpdateStats();
                _filteredModsView.Refresh();
                EndOperation($"Moved {moved} mod(s) successfully.");
            }
            catch (OperationCanceledException)
            {
                UpdateStats();
                EndOperation("Move operation cancelled.");
            }
            catch (Exception ex)
            {
                UpdateStats();
                EndOperation($"Error during move: {ex.Message}");
            }
        }

        [RelayCommand]
        public async Task OrganizeSelectedModsAsync(object? parameter)
        {
            if (_organizer == null) return;

            var selectedMods = ResolveSelectedMods(parameter);
            if (selectedMods.Count == 0) return;

            var readyMods = selectedMods.Where(m => m.CanMove).ToList();
            int unresolvedCount = selectedMods.Count(m => m.IsUnresolvedConflict);
            int skippedCount = selectedMods.Count(m => m.IsSkipped);
            int replaceCount = readyMods.Count(m => m.Resolution == ConflictResolution.ReplaceTarget);

            if (readyMods.Count == 0)
            {
                var msg = unresolvedCount > 0
                    ? $"None of the {selectedMods.Count} selected mod(s) are ready because {unresolvedCount} have unresolved conflicts. Click 'RESOLVE...' first."
                    : "None of the selected mods can be moved (marked as Skip or missing target paths).";
                SetActivity(msg);
                System.Windows.MessageBox.Show(msg, "Cannot Move Selection", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
                return;
            }

            var summaryLines = new List<string>
            {
                $"Move / update {readyMods.Count} selected mod(s) to the target folder?"
            };
            if (replaceCount > 0) summaryLines.Add($"• {replaceCount} conflicting target mod(s) will be replaced.");
            if (unresolvedCount > 0 || skippedCount > 0) summaryLines.Add($"• {unresolvedCount} unresolved and {skippedCount} skipped mod(s) in your selection will remain in Source.");

            if (System.Windows.MessageBox.Show(
                string.Join("\n", summaryLines),
                "Confirm Selected Move / Update",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes)
            {
                return;
            }

            BeginOperation("Moving Selected Mods", $"Moving {readyMods.Count} selected mod(s)...", indeterminate: false);
            var token = _operationCts!.Token;

            try
            {
                var moved = await Task.Run(() =>
                {
                    return _organizer.ExecuteMove(
                        readyMods,
                        SourceDirectory,
                        dryRun: false,
                        msg => Log(msg),
                        targetBasePath: TargetDirectory,
                        richProgress: ReportRichProgress,
                        cancellationToken: token);
                }, token);

                foreach (var m in readyMods.Where(m => string.IsNullOrEmpty(m.Path) || !Directory.Exists(m.Path)).ToList())
                {
                    Mods.Remove(m);
                }

                await Task.Run(() => _organizer.ReCheckConflicts(Mods.ToList(), TargetDirectory));
                await RefreshLibraryInPlaceAsync();
                UpdateStats();
                _filteredModsView.Refresh();
                EndOperation($"Moved / updated {moved} selected mod(s).");
            }
            catch (OperationCanceledException)
            {
                UpdateStats();
                EndOperation("Selected move cancelled.");
            }
            catch (Exception ex)
            {
                UpdateStats();
                EndOperation($"Error moving selected mods: {ex.Message}");
            }
        }

        [RelayCommand]
        public async Task DryRunPreviewAsync()
        {
            if (_organizer == null || Mods.Count == 0)
            {
                SetActivity("Scan mods first to preview organization.");
                return;
            }

            var previewMods = Mods.ToList();
            _organizer.ExecuteMove(previewMods, SourceDirectory, dryRun: true, msg => Log(msg), targetBasePath: TargetDirectory);

            var dialog = new DryRunWindow(previewMods)
            {
                Owner = System.Windows.Application.Current?.MainWindow
            };

            if (dialog.ShowDialog() == true && dialog.ExecuteRequested)
            {
                await OrganizeModsAsync();
            }
        }

        [RelayCommand]
        public async Task UndoLastMoveAsync()
        {
            if (_organizer == null || !_organizer.CanUndoLastMove) return;

            int count = _organizer.LastMoveBatch.Count;
            if (System.Windows.MessageBox.Show(
                $"Restore the last {count} moved mod(s) from the target folder back to their original source paths?",
                "Undo Last Move",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes)
            {
                return;
            }

            BeginOperation("Undoing Last Move", $"Restoring {count} mod(s) back to source...", indeterminate: true);
            int restored = await Task.Run(() => _organizer.UndoLastMove(TargetDirectory, Log));
            await RefreshLibraryInPlaceAsync();
            EndOperation($"Restored {restored} mod(s) back to Source.");
            await ScanDirectoryAsync();
        }

        [RelayCommand]
        public async Task RebuildLayoutAsync(object? parameter)
        {
            if (_organizer == null) return;
            var targets = ResolveSelectedMods(parameter);
            if (targets.Count == 0 && SelectedInspectorMod != null) targets.Add(SelectedInspectorMod);
            if (targets.Count == 0) return;

            BeginOperation("Rebuilding layout.json", $"Indexing files for {targets.Count} mod(s)...", indeterminate: true);
            int totalIndexed = 0;
            await Task.Run(() =>
            {
                foreach (var m in targets)
                {
                    totalIndexed += _organizer.RebuildModLayout(m);
                }
            });

            _filteredModsView.Refresh();
            UpdateStats();
            EndOperation($"Rebuilt layout.json for {targets.Count} mod(s) ({totalIndexed} VFS files indexed).");
        }

        public async Task HandleDroppedPathsAsync(string[] paths)
        {
            if (paths == null || paths.Length == 0 || IsBusy) return;

            if (string.IsNullOrWhiteSpace(SourceDirectory))
            {
                // If single directory dropped and SourceDirectory wasn't configured yet, adopt it as SourceDirectory
                if (paths.Length == 1 && Directory.Exists(paths[0]) && !File.Exists(Path.Combine(paths[0], "manifest.json")))
                {
                    SourceDirectory = paths[0];
                    _settings.Current.SourcePath = SourceDirectory;
                    SaveSettings();
                }
                else
                {
                    SetActivity("Set a Source Folder first before dropping mod packages/archives.");
                    return;
                }
            }

            BeginOperation("Importing Dropped Items", $"Copying {paths.Length} dropped item(s) into Source folder...", indeterminate: true);
            int imported = 0;
            await Task.Run(() =>
            {
                Directory.CreateDirectory(SourceDirectory);
                foreach (var p in paths)
                {
                    try
                    {
                        var fullSourceRoot = Path.GetFullPath(SourceDirectory).TrimEnd(Path.DirectorySeparatorChar);
                        var fullDropped = Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar);
                        if (fullDropped.StartsWith(fullSourceRoot, StringComparison.OrdinalIgnoreCase))
                        {
                            imported++;
                            continue; // Already inside SourceDirectory
                        }

                        if (File.Exists(p) && ArchiveExtractor.IsArchive(p))
                        {
                            var dest = Path.Combine(SourceDirectory, Path.GetFileName(p));
                            File.Copy(p, dest, overwrite: true);
                            imported++;
                        }
                        else if (Directory.Exists(p))
                        {
                            var destDir = Path.Combine(SourceDirectory, new DirectoryInfo(p).Name);
                            _organizer?.MoveDirectorySafe(p, destDir);
                            imported++;
                        }
                    }
                    catch (Exception ex)
                    {
                        Log($"Could not import '{p}': {ex.Message}");
                    }
                }
            });

            EndOperation($"Imported {imported} dropped item(s).");
            if (!string.IsNullOrWhiteSpace(TargetDirectory))
            {
                await ScanDirectoryAsync();
            }
        }

        [RelayCommand]
        public async Task ShowSettingsAsync()
        {
            var settingsWindow = new SettingsWindow(_settings, _db)
            {
                Owner = System.Windows.Application.Current?.MainWindow
            };
            if (settingsWindow.ShowDialog() == true)
            {
                SourceDirectory = _settings.Current.SourcePath;
                TargetDirectory = _settings.Current.TargetPath;
                CommunityDirectory = _settings.Current.CommunityPath;
                OnPropertyChanged(nameof(MsfsLaunchTooltip));

                if (_organizer != null && Mods.Count > 0 && !string.IsNullOrWhiteSpace(TargetDirectory))
                {
                    _organizer.ReAnalyzeMods(Mods.ToList(), Mods.ToList(), TargetDirectory);
                    _filteredModsView.Refresh();
                }

                if (settingsWindow.SceneryStructureChanged &&
                    _organizer != null &&
                    !string.IsNullOrWhiteSpace(TargetDirectory) &&
                    Directory.Exists(TargetDirectory))
                {
                    var plan = await Task.Run(() => _organizer.PlanInstalledSceneryReorganization(TargetDirectory));
                    if (plan.Count > 0)
                    {
                        string linkNote = !string.IsNullOrWhiteSpace(CommunityDirectory)
                            ? "\n\nActive MSFS Community symlinks will be updated automatically."
                            : string.Empty;

                        var answer = System.Windows.MessageBox.Show(
                            $"Your Scenery Country / State folder setting changed.\n\n{plan.Count} installed scenery mod(s) can be reorganized now to match the new folder structure.{linkNote}\n\nReorganize all {plan.Count} scenery mod(s) now?",
                            "Reorganize Installed Scenery?",
                            System.Windows.MessageBoxButton.YesNo,
                            System.Windows.MessageBoxImage.Question);

                        if (answer == System.Windows.MessageBoxResult.Yes)
                        {
                            BeginOperation("Reorganizing Scenery Folders", $"Moving {plan.Count} scenery mod(s)...", indeterminate: false);
                            try
                            {
                                var token = _operationCts!.Token;
                                var (moved, relinked) = await Task.Run(() =>
                                    _organizer.ReorganizeInstalledSceneries(TargetDirectory, plan, Log, ReportRichProgress, token), token);

                                await RefreshLibraryInPlaceAsync();
                                string relinkText = relinked > 0 ? $" and updated {relinked} Community link(s)" : string.Empty;
                                EndOperation($"Reorganized {moved} scenery mod(s){relinkText}.");
                                return;
                            }
                            catch (OperationCanceledException)
                            {
                                await RefreshLibraryInPlaceAsync();
                                EndOperation("Scenery reorganization cancelled.");
                                return;
                            }
                            catch (Exception ex)
                            {
                                await RefreshLibraryInPlaceAsync();
                                EndOperation($"Error reorganizing scenery: {ex.Message}");
                                return;
                            }
                        }
                    }
                }

                await RefreshLibraryInPlaceAsync();
                SetActivity("Settings saved.");
            }
        }

        [RelayCommand]
        public async Task EditMetadataAsync(object? parameter)
        {
            if (_db == null || _organizer == null) return;

            var selectedMods = ResolveSelectedMods(parameter);
            if (selectedMods.Count == 0) return;

            var vm = new MetadataEditorViewModel(_db, _organizer.Overrides, selectedMods);
            var editor = new MetadataEditorWindow(vm)
            {
                Owner = System.Windows.Application.Current?.MainWindow
            };

            if (editor.ShowDialog() == true)
            {
                BeginOperation("Updating Metadata Overrides", $"Re-analyzing {selectedMods.Count} mod(s)...", indeterminate: true);
                var allModsSnapshot = Mods.ToList();
                await Task.Run(() => _organizer.ReAnalyzeMods(selectedMods, allModsSnapshot, TargetDirectory, SourceDirectory));
                UpdateStats();
                _filteredModsView.Refresh();
                EndOperation($"Updated metadata for {selectedMods.Count} mod(s).");
            }
        }

        [RelayCommand]
        public void ResolveConflict(object? parameter)
        {
            if (_organizer == null) return;

            var selectedMods = ResolveSelectedMods(parameter);
            if (selectedMods.Count == 0) return;

            int initialCount = Mods.Count;

            var vm = new ConflictResolutionViewModel(
                selectedMods,
                Mods,
                recheckConflicts: () => _organizer.ReCheckConflicts(Mods, TargetDirectory),
                deleteSourceModFunc: modToDelete =>
                {
                    if (_organizer.DeleteSourceMod(modToDelete, SourceDirectory, Log))
                    {
                        Mods.Remove(modToDelete);
                        _organizer.ReCheckConflicts(Mods, TargetDirectory);
                        return true;
                    }
                    return false;
                },
                overrides: _organizer.Overrides);

            var dialog = new ConflictResolutionWindow(vm)
            {
                Owner = System.Windows.Application.Current?.MainWindow
            };

            bool? result = dialog.ShowDialog();
            if (result == true || Mods.Count != initialCount)
            {
                UpdateStats();
                _filteredModsView.Refresh();
                if (!vm.ModDeletedFromSource)
                {
                    SetActivity(selectedMods.Count == 1
                        ? $"Conflict decision for '{selectedMods[0].Name}': {selectedMods[0].StatusBadgeText}"
                        : $"Applied conflict decision across {selectedMods.Count} selected mods.");
                }
            }
        }

        [RelayCommand]
        public void ToggleSkipMod(object? parameter)
        {
            var selectedMods = ResolveSelectedMods(parameter);
            if (selectedMods.Count == 0) return;

            bool allAlreadySkipped = selectedMods.All(m => m.IsSkipped);
            foreach (var mod in selectedMods)
            {
                mod.Resolution = allAlreadySkipped ? ConflictResolution.Unresolved : ConflictResolution.Skip;
            }

            _organizer?.ReCheckConflicts(Mods, TargetDirectory);
            UpdateStats();
            _filteredModsView.Refresh();
            SetActivity(allAlreadySkipped
                ? $"Un-skipped {selectedMods.Count} mod(s)."
                : $"Marked {selectedMods.Count} mod(s) as Skipped.");
        }

        [RelayCommand]
        public void ToggleIgnoreIcaoConflict(object? parameter)
        {
            if (_organizer == null) return;

            var selectedMods = ResolveSelectedMods(parameter);
            if (selectedMods.Count == 0) return;

            bool enableIgnore = !selectedMods.All(m => m.IgnoreIcaoConflict);
            _organizer.SetIgnoreIcaoConflict(selectedMods, enableIgnore);
            _organizer.ReCheckConflicts(Mods, TargetDirectory);
            UpdateStats();
            _filteredModsView.Refresh();

            SetActivity(enableIgnore
                ? $"Marked {selectedMods.Count} mod(s) as Scenery Addon / Fix (ICAO conflicts ignored)."
                : $"Re-enabled ICAO conflict checks for {selectedMods.Count} mod(s).");
        }

        [RelayCommand]
        public void KeepVersion(object? parameter)
        {
            if (_organizer == null) return;

            var selectedMods = ResolveSelectedMods(parameter);
            if (selectedMods.Count == 0) return;

            var selectedSet = new HashSet<Mod>(selectedMods);
            bool changedAny = false;
            foreach (var selectedMod in selectedMods)
            {
                var duplicates = Mods.Where(m => string.Equals(m.Name, selectedMod.Name, StringComparison.OrdinalIgnoreCase)).ToList();

                if (duplicates.Count > 1)
                {
                    foreach (var m in duplicates)
                    {
                        if (m == selectedMod)
                        {
                            m.IsManuallySelectedVersion = true;
                            m.Resolution = ConflictResolution.Unresolved;
                        }
                        else if (!selectedSet.Contains(m))
                        {
                            m.IsManuallySelectedVersion = false;
                            m.Resolution = ConflictResolution.Skip;
                        }
                    }
                    changedAny = true;
                }
                else if (selectedMod.ConflictingSourceMods.Count > 0)
                {
                    foreach (var other in selectedMod.ConflictingSourceMods.ToList())
                    {
                        if (!selectedSet.Contains(other))
                        {
                            other.Resolution = ConflictResolution.Skip;
                        }
                    }
                    selectedMod.Resolution = ConflictResolution.KeepThisSkipOthers;
                    changedAny = true;
                }
            }

            if (changedAny)
            {
                _organizer.ReCheckConflicts(Mods, TargetDirectory);
                UpdateStats();
                _filteredModsView.Refresh();
                SetActivity($"Updated preferred version selection for {selectedMods.Count} mod(s).");
            }
        }

        [RelayCommand]
        public void NavigateSection(string? sectionKey)
        {
            ActiveSectionIndex = sectionKey switch
            {
                "Install" => 0,
                "Library" => 1,
                "World" => 2,
                "Storage" => 3,
                "History" => 4,
                _ => 0
            };

            if (ActiveSectionIndex > 0 && Library.InstalledMods.Count == 0 && _organizer != null && !string.IsNullOrWhiteSpace(TargetDirectory) && Directory.Exists(TargetDirectory))
            {
                _ = Library.RebindAndLoadAsync(TargetDirectory, _db, _organizer, forceFullRescan: false);
            }
        }

        private async Task RefreshLibraryInPlaceAsync()
        {
            if (_organizer != null && !string.IsNullOrWhiteSpace(TargetDirectory) && Directory.Exists(TargetDirectory))
            {
                await Library.RebindAndLoadAsync(TargetDirectory, _db, _organizer, forceFullRescan: false);
                InstalledTargetCount = Library.InstalledMods.Count;
            }
        }

        [RelayCommand]
        public void ShowInstalledMods()
        {
            if (string.IsNullOrWhiteSpace(TargetDirectory))
            {
                SetActivity("Please set your Target Folder first to view My Library.");
                return;
            }

            NavigateSection("Library");
        }

        [RelayCommand]
        public void ShowManual()
        {
            var manual = new ManualWindow(initialChapter: 0)
            {
                Owner = System.Windows.Application.Current?.MainWindow
            };
            manual.Show();
        }

        [RelayCommand]
        public void ShowAbout()
        {
            var manual = new ManualWindow(initialChapter: 6)
            {
                Owner = System.Windows.Application.Current?.MainWindow
            };
            manual.Show();
        }

        [RelayCommand]
        public void LaunchApp()
        {
            if (string.IsNullOrWhiteSpace(_settings.Current.LaunchAppPath))
            {
                SetActivity("Configure an External Tool path in Settings first.");
                return;
            }

            if (!File.Exists(_settings.Current.LaunchAppPath))
            {
                SetActivity($"External tool not found: {_settings.Current.LaunchAppPath}");
                return;
            }

            try
            {
                SetActivity($"Launching {Path.GetFileName(_settings.Current.LaunchAppPath)}...");
                Process.Start(new ProcessStartInfo
                {
                    FileName = _settings.Current.LaunchAppPath,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                SetActivity($"Failed to launch external tool: {ex.Message}");
            }
        }

        public string MsfsLaunchTooltip => string.IsNullOrWhiteSpace(_settings.Current.MsfsLaunchPath)
            ? "Launch Microsoft Flight Simulator (auto-detects MS Store / Steam)"
            : $"Launch {MsfsLauncher.DescribeLaunchTarget(_settings.Current.MsfsLaunchPath)}";

        [RelayCommand]
        public void LaunchMsfs()
        {
            if (_settings.Current.LaunchExternalWithMsfs &&
                !string.IsNullOrWhiteSpace(_settings.Current.LaunchAppPath) &&
                File.Exists(_settings.Current.LaunchAppPath))
            {
                LaunchApp();
            }

            if (string.IsNullOrWhiteSpace(_settings.Current.MsfsLaunchPath))
            {
                var detected = MsfsLauncher.DetectInstallations();
                if (detected.Count > 0)
                {
                    _settings.Current.MsfsLaunchPath = detected[0].LaunchTarget;
                    _settings.Save();
                    OnPropertyChanged(nameof(MsfsLaunchTooltip));
                }
            }

            var (_, message) = MsfsLauncher.Launch(_settings.Current.MsfsLaunchPath);
            SetActivity(message);
        }

        [RelayCommand]
        public void ClearSceneryIndexes()
        {
            if (SceneryCacheCleaner.IsSimulatorRunning())
            {
                System.Windows.MessageBox.Show(
                    "Microsoft Flight Simulator is currently running.\n\nPlease close MSFS before clearing SceneryIndexes.",
                    "Simulator Running",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
                return;
            }

            var locations = SceneryCacheCleaner.DiscoverSceneryIndexFolders();
            int totalFiles = locations.Sum(l => l.IndexFileCount);
            if (locations.Count == 0 || totalFiles == 0)
            {
                SetActivity("MSFS SceneryIndexes cache is already clean (0 index files found).");
                System.Windows.MessageBox.Show(
                    "No MSFS SceneryIndexes (.dat) cache files were found — your scenery cache is already clean.",
                    "Scenery Cache Clean",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Information);
                return;
            }

            var summaryLines = string.Join("\n", locations.Select(l => $"• {l.SimLabel}: {l.IndexFileCount} index file(s) ({l.FormattedSize})"));
            if (System.Windows.MessageBox.Show(
                $"Clear cached MSFS SceneryIndexes?\n\n{summaryLines}\n\nMSFS will automatically rebuild clean scenery indexes on next startup.",
                "Clear MSFS SceneryIndexes",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes)
            {
                return;
            }

            var (deleted, freedBytes) = SceneryCacheCleaner.ClearSceneryIndexes(locations);
            SetActivity($"Cleared {deleted} MSFS SceneryIndexes file(s) ({freedBytes / 1024.0:0.0} KB).");
        }

        [RelayCommand]
        public void OpenFolder(object? parameter)
        {
            if (parameter is string folderPath)
            {
                if (!string.IsNullOrEmpty(folderPath) && Directory.Exists(folderPath))
                    Process.Start("explorer.exe", folderPath);
                return;
            }

            var targets = ResolveSelectedMods(parameter);
            foreach (var mod in targets.Take(5))
            {
                if (!string.IsNullOrEmpty(mod.Path) && Directory.Exists(mod.Path))
                {
                    Process.Start("explorer.exe", mod.Path);
                }
            }
        }

        [RelayCommand]
        public void OpenCompanionFile(object? parameter)
        {
            string? filePath = parameter as string;
            if (filePath == null && parameter is Mod mod)
            {
                filePath = mod.CompanionFiles.FirstOrDefault();
            }
            else if (filePath == null && SelectedInspectorMod != null)
            {
                filePath = SelectedInspectorMod.CompanionFiles.FirstOrDefault();
            }

            if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = filePath,
                        UseShellExecute = true
                    });
                }
                catch (Exception ex)
                {
                    SetActivity($"Could not open file: {ex.Message}");
                }
            }
        }
    }
}
