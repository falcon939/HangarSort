using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Forms;
using MsfsModOrganizer.Services;

namespace MsfsModOrganizer
{
    public sealed class SelectableCountryOption : INotifyPropertyChanged
    {
        private bool _isSelected;
        public string Code { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public partial class SettingsWindow : Window
    {
        private readonly SettingsManager _settings;
        private readonly IModDatabase? _db;
        private readonly List<SelectableCountryOption> _allCountries = new();
        private bool _syncingCountryText;

        private string _initialRegionMode = "All";
        private string _initialRegionCountriesNormalized = string.Empty;

        /// <summary>
        /// True when the user saved changes to SceneryRegionMode or the selected Country/State countries.
        /// Used by MainViewModel to prompt for in-place reorganization of existing installed sceneries.
        /// </summary>
        public bool SceneryStructureChanged { get; private set; }

        public SettingsWindow(SettingsManager settings, IModDatabase? db = null)
        {
            InitializeComponent();
            _settings = settings;
            _db = db;
            BuildCountryOptions();
            LoadSettings();
            SelectSection(0);
        }

        public void SelectSection(int index)
        {
            if (PanelFolders == null || PanelScenery == null || PanelLaunchers == null || PanelGeneral == null)
                return;

            NavFoldersBtn.Tag = (index == 0);
            NavSceneryBtn.Tag = (index == 1);
            NavLaunchersBtn.Tag = (index == 2);
            NavGeneralBtn.Tag = (index == 3);

            PanelFolders.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
            PanelScenery.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
            PanelLaunchers.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
            PanelGeneral.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;

            switch (index)
            {
                case 0:
                    SectionTitleText.Text = "Folders & Community Linker";
                    SectionSubtitleText.Text = "Configure where downloaded addons come from, where they are stored, and how they link into MSFS.";
                    break;
                case 1:
                    SectionTitleText.Text = "Scenery Folder Structure";
                    SectionSubtitleText.Text = "Control whether airport sceneries are grouped into Country / State subfolders or placed directly under each Country.";
                    break;
                case 2:
                    SectionTitleText.Text = "MSFS & External Launchers";
                    SectionSubtitleText.Text = "Set up one-click launch targets for Microsoft Flight Simulator and optional companion tools.";
                    break;
                case 3:
                    SectionTitleText.Text = "General & Encrypted Archives";
                    SectionSubtitleText.Text = "Choose your visual theme, file cleanup behavior, and DPAPI-protected archive passwords.";
                    break;
            }

            ContentScrollViewer?.ScrollToTop();
        }

        private void NavSection_Click(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.Button btn &&
                int.TryParse(btn.CommandParameter?.ToString(), out int idx))
            {
                SelectSection(idx);
            }
        }

        private void BuildCountryOptions()
        {
            _allCountries.Clear();
            if (_db != null && _db.Countries.Count > 0)
            {
                foreach (var c in _db.Countries.Values
                    .Where(c => !string.IsNullOrWhiteSpace(c.Code) && !string.IsNullOrWhiteSpace(c.Name))
                    .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
                {
                    _allCountries.Add(new SelectableCountryOption
                    {
                        Code = c.Code.ToUpperInvariant(),
                        Name = c.Name
                    });
                }
            }
            else
            {
                (string Code, string Name)[] fallback =
                {
                    ("AU", "Australia"), ("BR", "Brazil"), ("CA", "Canada"), ("CH", "Switzerland"),
                    ("CN", "China"), ("DE", "Germany"), ("ES", "Spain"), ("FR", "France"),
                    ("GB", "United Kingdom"), ("IT", "Italy"), ("JP", "Japan"), ("NL", "Netherlands"),
                    ("NO", "Norway"), ("NZ", "New Zealand"), ("SE", "Sweden"), ("US", "United States")
                };
                foreach (var (code, name) in fallback)
                {
                    _allCountries.Add(new SelectableCountryOption { Code = code, Name = name });
                }
            }
        }

        private void LoadSettings()
        {
            SourcePathTextBox.Text = _settings.Current.SourcePath;
            TargetPathTextBox.Text = _settings.Current.TargetPath;
            CommunityPathTextBox.Text = _settings.Current.CommunityPath;
            AutoLinkNewModsCheckBox.IsChecked = _settings.Current.AutoLinkNewMods;

            var detectedCommunities = CommunityLinker.DetectCommunityFolders();
            if (string.IsNullOrWhiteSpace(CommunityPathTextBox.Text) && detectedCommunities.Count > 0)
            {
                var firstNonMatching = detectedCommunities.FirstOrDefault(c =>
                    !string.Equals(c.CommunityPath.TrimEnd('\\', '/'), TargetPathTextBox.Text.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase));
                if (firstNonMatching != null)
                {
                    CommunityPathTextBox.Text = firstNonMatching.CommunityPath;
                    CommunityDetectStatusText.Text = $"Auto-detected Community ({firstNonMatching.SimLabel})";
                    CommunityDetectStatusText.Visibility = Visibility.Visible;
                }
            }

            LaunchAppPathTextBox.Text = _settings.Current.LaunchAppPath;
            MsfsLaunchPathTextBox.Text = _settings.Current.MsfsLaunchPath;

            var detected = MsfsLauncher.DetectInstallations();
            if (string.IsNullOrWhiteSpace(MsfsLaunchPathTextBox.Text) && detected.Count > 0)
            {
                MsfsLaunchPathTextBox.Text = detected[0].LaunchTarget;
            }

            if (detected.Count > 0)
            {
                var detectedList = string.Join("  •  ", detected.Select(d => d.DisplayName));
                var activeLabel = !string.IsNullOrWhiteSpace(MsfsLaunchPathTextBox.Text)
                    ? MsfsLauncher.DescribeLaunchTarget(MsfsLaunchPathTextBox.Text)
                    : "None";
                MsfsDetectStatusText.Text = $"Auto-detected on PC: {detectedList}  (Active: {activeLabel})";
                MsfsDetectStatusText.Visibility = Visibility.Visible;
            }
            else if (!string.IsNullOrWhiteSpace(MsfsLaunchPathTextBox.Text))
            {
                MsfsDetectStatusText.Text = $"Active: {MsfsLauncher.DescribeLaunchTarget(MsfsLaunchPathTextBox.Text)}";
                MsfsDetectStatusText.Visibility = Visibility.Visible;
            }

            string themeValue = _settings.Current.Theme ?? "dark";
            foreach (System.Windows.Controls.ComboBoxItem item in ThemeComboBox.Items)
            {
                if (item.Tag?.ToString() == themeValue)
                {
                    ThemeComboBox.SelectedItem = item;
                    break;
                }
            }

            string regionMode = string.IsNullOrWhiteSpace(_settings.Current.SceneryRegionMode)
                ? "All"
                : _settings.Current.SceneryRegionMode;
            _initialRegionMode = regionMode;
            var (initialValidCodes, _) = AppSettings.ValidateCountryEntries(
                _settings.Current.SceneryRegionCountries,
                _db?.Countries);
            _initialRegionCountriesNormalized = NormalizeCountryCodeKey(initialValidCodes);

            foreach (System.Windows.Controls.ComboBoxItem item in SceneryRegionModeComboBox.Items)
            {
                if (string.Equals(item.Tag?.ToString(), regionMode, StringComparison.OrdinalIgnoreCase))
                {
                    SceneryRegionModeComboBox.SelectedItem = item;
                    break;
                }
            }
            _syncingCountryText = true;
            SceneryRegionCountriesTextBox.Text = _settings.Current.SceneryRegionCountries ?? string.Empty;
            _syncingCountryText = false;
            SyncCheckboxesAndValidateFromText();
            UpdateSceneryRegionInputVisibility();
            UpdateSceneryPreview();

            LaunchExternalWithMsfsCheckBox.IsChecked = _settings.Current.LaunchExternalWithMsfs;
            IncludeCompanionsCheckBox.IsChecked = _settings.Current.IncludeCompanionFiles;
            DeleteArchivesCheckBox.IsChecked = _settings.Current.DeleteArchivesAfterExtraction;
            UseRecycleBinCheckBox.IsChecked = _settings.Current.UseRecycleBin;
            TryDefaultPasswordCheckBox.IsChecked = _settings.Current.TryDefaultPassword;
            DefaultPasswordInput.Password = _settings.Current.DefaultPassword;

            if (_settings.Current.PasswordSource == "LastUsed")
            {
                UseLastUsedPasswordRadio.IsChecked = true;
            }
            else
            {
                UseDefaultPasswordRadio.IsChecked = true;
            }
        }

        private static string NormalizeCountryCodeKey(IEnumerable<string> codes)
        {
            return string.Join(",", codes
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Select(c => c.Trim().ToUpperInvariant())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(c => c, StringComparer.OrdinalIgnoreCase));
        }

        private void BrowseSource_Click(object sender, RoutedEventArgs e)
        {
            using var dialog = new FolderBrowserDialog { SelectedPath = SourcePathTextBox.Text };
            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                SourcePathTextBox.Text = dialog.SelectedPath;
            }
        }

        private void BrowseTarget_Click(object sender, RoutedEventArgs e)
        {
            using var dialog = new FolderBrowserDialog { SelectedPath = TargetPathTextBox.Text };
            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                TargetPathTextBox.Text = dialog.SelectedPath;
            }
        }

        private void AutoDetectCommunity_Click(object sender, RoutedEventArgs e)
        {
            var detected = CommunityLinker.DetectCommunityFolders();
            if (detected.Count == 0)
            {
                CommunityDetectStatusText.Text = "Could not locate UserCfg.opt — use Browse... to select your MSFS Community folder.";
                CommunityDetectStatusText.Visibility = Visibility.Visible;
                return;
            }

            if (detected.Count == 1)
            {
                CommunityPathTextBox.Text = detected[0].CommunityPath;
                CommunityDetectStatusText.Text = $"Detected ({detected[0].SimLabel}): {detected[0].CommunityPath}";
                CommunityDetectStatusText.Visibility = Visibility.Visible;
                return;
            }

            var menu = new System.Windows.Controls.ContextMenu();
            foreach (var opt in detected)
            {
                var captured = opt;
                var item = new System.Windows.Controls.MenuItem { Header = $"{captured.SimLabel} — {captured.CommunityPath}" };
                item.Click += (_, _) =>
                {
                    CommunityPathTextBox.Text = captured.CommunityPath;
                    CommunityDetectStatusText.Text = $"Selected ({captured.SimLabel})";
                    CommunityDetectStatusText.Visibility = Visibility.Visible;
                };
                menu.Items.Add(item);
            }
            menu.PlacementTarget = AutoDetectCommunityButton;
            menu.IsOpen = true;
        }

        private void BrowseCommunity_Click(object sender, RoutedEventArgs e)
        {
            using var dialog = new FolderBrowserDialog { SelectedPath = CommunityPathTextBox.Text };
            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                CommunityPathTextBox.Text = dialog.SelectedPath;
                CommunityDetectStatusText.Visibility = Visibility.Collapsed;
            }
        }

        private void BrowseApp_Click(object sender, RoutedEventArgs e)
        {
            using var dialog = new OpenFileDialog
            {
                Filter = "Executable files (*.exe)|*.exe|All files (*.*)|*.*",
                Title = "Select External Application to Launch"
            };
            if (!string.IsNullOrWhiteSpace(LaunchAppPathTextBox.Text))
            {
                try { dialog.InitialDirectory = System.IO.Path.GetDirectoryName(LaunchAppPathTextBox.Text); } catch { }
            }

            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                LaunchAppPathTextBox.Text = dialog.FileName;
            }
        }

        private void AutoDetectMsfs_Click(object sender, RoutedEventArgs e)
        {
            var detected = MsfsLauncher.DetectInstallations();
            if (detected.Count == 0)
            {
                MsfsDetectStatusText.Text = "No MS Store or Steam MSFS installation detected — use Browse... to select your .exe.";
                MsfsDetectStatusText.Visibility = Visibility.Visible;
                return;
            }

            if (detected.Count == 1)
            {
                MsfsLaunchPathTextBox.Text = detected[0].LaunchTarget;
                MsfsDetectStatusText.Text = $"Detected: {detected[0].DisplayName}";
                MsfsDetectStatusText.Visibility = Visibility.Visible;
                return;
            }

            var menu = new System.Windows.Controls.ContextMenu();
            foreach (var option in detected)
            {
                var captured = option;
                var item = new System.Windows.Controls.MenuItem { Header = captured.DisplayName };
                item.Click += (_, _) =>
                {
                    MsfsLaunchPathTextBox.Text = captured.LaunchTarget;
                    MsfsDetectStatusText.Text = $"Selected: {captured.DisplayName}";
                    MsfsDetectStatusText.Visibility = Visibility.Visible;
                };
                menu.Items.Add(item);
            }
            menu.PlacementTarget = AutoDetectMsfsButton;
            menu.IsOpen = true;
        }

        private void BrowseMsfs_Click(object sender, RoutedEventArgs e)
        {
            using var dialog = new OpenFileDialog
            {
                Filter = "Executable files (*.exe)|*.exe|All files (*.*)|*.*",
                Title = "Select Microsoft Flight Simulator Executable"
            };
            if (!string.IsNullOrWhiteSpace(MsfsLaunchPathTextBox.Text) &&
                !MsfsLaunchPathTextBox.Text.Contains("://") &&
                !MsfsLaunchPathTextBox.Text.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            {
                try { dialog.InitialDirectory = System.IO.Path.GetDirectoryName(MsfsLaunchPathTextBox.Text); } catch { }
            }

            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                MsfsLaunchPathTextBox.Text = dialog.FileName;
                MsfsDetectStatusText.Visibility = Visibility.Collapsed;
            }
        }

        private void SceneryRegionMode_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            UpdateSceneryRegionInputVisibility();
            UpdateSceneryPreview();
        }

        private void UpdateSceneryRegionInputVisibility()
        {
            if (SceneryRegionPickerPanel == null || SceneryRegionModeComboBox == null) return;
            var mode = (SceneryRegionModeComboBox.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag?.ToString();
            SceneryRegionPickerPanel.Visibility = string.Equals(mode, "SelectedOnly", StringComparison.OrdinalIgnoreCase)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void UpdateSceneryPreview()
        {
            if (PreviewUsPathText == null || PreviewNlPathText == null || SceneryRegionModeComboBox == null) return;

            var mode = (SceneryRegionModeComboBox.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag?.ToString() ?? "All";
            var previewSettings = new AppSettings
            {
                SceneryRegionMode = mode,
                SceneryRegionCountries = SceneryRegionCountriesTextBox?.Text ?? string.Empty
            };

            bool usUsesState = previewSettings.ShouldUseRegionSubfolder("US", "United States");
            bool nlUsesState = previewSettings.ShouldUseRegionSubfolder("NL", "Netherlands");

            PreviewUsPathText.Text = usUsesState
                ? @"US (KJFK):  Scenery\North America\United States\New York\inibuilds-kjfk"
                : @"US (KJFK):  Scenery\North America\United States\inibuilds-kjfk";

            PreviewNlPathText.Text = nlUsesState
                ? @"NL (EHAM):  Scenery\Europe\Netherlands\North Holland\flytampa-eham"
                : @"NL (EHAM):  Scenery\Europe\Netherlands\flytampa-eham";
        }

        private void SceneryRegionCountries_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            if (_syncingCountryText) return;
            SyncCheckboxesAndValidateFromText();
        }

        private void CountrySearch_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            RefreshCountryPickerList();
        }

        private void CountryOption_CheckChanged(object sender, RoutedEventArgs e)
        {
            if (_syncingCountryText) return;
            var selectedCodes = _allCountries
                .Where(c => c.IsSelected)
                .Select(c => c.Code)
                .ToList();

            _syncingCountryText = true;
            SceneryRegionCountriesTextBox.Text = string.Join(", ", selectedCodes);
            _syncingCountryText = false;

            UpdateValidationBanner(selectedCodes, new List<string>());
            UpdateSceneryPreview();
        }

        private void PresetLargeCountries_Click(object sender, RoutedEventArgs e)
        {
            _syncingCountryText = true;
            SceneryRegionCountriesTextBox.Text = "US, CA, AU, BR, DE, GB, FR";
            _syncingCountryText = false;
            SyncCheckboxesAndValidateFromText();
        }

        private void ClearCountries_Click(object sender, RoutedEventArgs e)
        {
            _syncingCountryText = true;
            SceneryRegionCountriesTextBox.Text = string.Empty;
            _syncingCountryText = false;
            SyncCheckboxesAndValidateFromText();
        }

        private void SyncCheckboxesAndValidateFromText()
        {
            var (validCodes, invalidTokens) = AppSettings.ValidateCountryEntries(
                SceneryRegionCountriesTextBox.Text,
                _db?.Countries);

            var validSet = new HashSet<string>(validCodes, StringComparer.OrdinalIgnoreCase);
            foreach (var c in _allCountries)
            {
                c.IsSelected = validSet.Contains(c.Code);
            }

            UpdateValidationBanner(validCodes, invalidTokens);
            RefreshCountryPickerList();
            UpdateSceneryPreview();
        }

        private void RefreshCountryPickerList()
        {
            if (CountryPickerListBox == null) return;
            var query = CountrySearchTextBox?.Text?.Trim() ?? string.Empty;

            IEnumerable<SelectableCountryOption> filtered = _allCountries;
            if (!string.IsNullOrEmpty(query))
            {
                filtered = filtered.Where(c =>
                    c.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    c.Code.Contains(query, StringComparison.OrdinalIgnoreCase));
            }

            CountryPickerListBox.ItemsSource = filtered
                .OrderByDescending(c => c.IsSelected)
                .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private void UpdateValidationBanner(List<string> validCodes, List<string> invalidTokens)
        {
            if (SceneryRegionValidationText == null) return;

            if (invalidTokens.Count > 0)
            {
                SceneryRegionValidationText.Text =
                    $"Unrecognized country: {string.Join(", ", invalidTokens.Select(t => $"'{t}'"))} — fix spelling or pick from the list below.";
                SceneryRegionValidationText.Foreground =
                    (System.Windows.Media.Brush)FindResource("StatusConflictBrush");
                return;
            }

            if (validCodes.Count == 0)
            {
                SceneryRegionValidationText.Text =
                    "No countries selected yet — check countries below to give them State/Region subfolders.";
                SceneryRegionValidationText.Foreground =
                    (System.Windows.Media.Brush)FindResource("SidebarSubTextBrush");
                return;
            }

            var names = validCodes
                .Select(code => _allCountries.FirstOrDefault(c => c.Code == code)?.Name ?? code)
                .Take(6)
                .ToList();
            string suffix = validCodes.Count > 6 ? $" (+{validCodes.Count - 6} more)" : string.Empty;
            SceneryRegionValidationText.Text = $"✓ {validCodes.Count} verified: {string.Join(", ", names)}{suffix}";
            SceneryRegionValidationText.Foreground =
                (System.Windows.Media.Brush)FindResource("StatusReadyBrush");
        }

        public bool TrySaveSettings(bool showValidationPopup = true)
        {
            var selectedRegionModeTag = (SceneryRegionModeComboBox.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag?.ToString() ?? "All";
            string newCountriesNormalized = _initialRegionCountriesNormalized;

            if (string.Equals(selectedRegionModeTag, "SelectedOnly", StringComparison.OrdinalIgnoreCase))
            {
                var (validCodes, invalidTokens) = AppSettings.ValidateCountryEntries(
                    SceneryRegionCountriesTextBox.Text,
                    _db?.Countries);

                if (invalidTokens.Count > 0)
                {
                    SelectSection(1);
                    if (showValidationPopup)
                    {
                        System.Windows.MessageBox.Show(
                            $"Please fix or remove unrecognized country entries before saving:\n\n{string.Join(", ", invalidTokens)}\n\nTip: Use the searchable country checklist to pick valid countries.",
                            "Invalid Country Selection",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                    }
                    return false;
                }

                SceneryRegionCountriesTextBox.Text = string.Join(", ", validCodes);
                newCountriesNormalized = NormalizeCountryCodeKey(validCodes);
            }

            bool modeChanged = !string.Equals(_initialRegionMode, selectedRegionModeTag, StringComparison.OrdinalIgnoreCase);
            bool countriesChanged = string.Equals(selectedRegionModeTag, "SelectedOnly", StringComparison.OrdinalIgnoreCase) &&
                                    !string.Equals(_initialRegionCountriesNormalized, newCountriesNormalized, StringComparison.OrdinalIgnoreCase);
            SceneryStructureChanged = modeChanged || countriesChanged;

            _settings.Current.SourcePath = SourcePathTextBox.Text;
            _settings.Current.TargetPath = TargetPathTextBox.Text;
            _settings.Current.CommunityPath = CommunityPathTextBox.Text;
            _settings.Current.AutoLinkNewMods = AutoLinkNewModsCheckBox.IsChecked == true;
            _settings.Current.LaunchAppPath = LaunchAppPathTextBox.Text;
            _settings.Current.MsfsLaunchPath = MsfsLaunchPathTextBox.Text;
            _settings.Current.LaunchExternalWithMsfs = LaunchExternalWithMsfsCheckBox.IsChecked == true;

            if (ThemeComboBox.SelectedItem is System.Windows.Controls.ComboBoxItem selectedTheme)
            {
                _settings.Current.Theme = selectedTheme.Tag?.ToString() ?? "dark";
            }

            _settings.Current.SceneryRegionMode = selectedRegionModeTag;
            _settings.Current.SceneryRegionCountries = SceneryRegionCountriesTextBox.Text;

            _settings.Current.IncludeCompanionFiles = IncludeCompanionsCheckBox.IsChecked == true;
            _settings.Current.DeleteArchivesAfterExtraction = DeleteArchivesCheckBox.IsChecked == true;
            _settings.Current.UseRecycleBin = UseRecycleBinCheckBox.IsChecked == true;
            _settings.Current.TryDefaultPassword = TryDefaultPasswordCheckBox.IsChecked == true;
            _settings.Current.DefaultPassword = DefaultPasswordInput.Password;
            _settings.Current.PasswordSource = UseLastUsedPasswordRadio.IsChecked == true ? "LastUsed" : "Default";

            if (!_settings.Current.TryDefaultPassword || _settings.Current.PasswordSource != "LastUsed")
            {
                _settings.Current.LastUsedPassword = string.Empty;
            }

            _settings.Save();
            App.ApplyTheme(_settings.Current.Theme);
            return true;
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (!TrySaveSettings(showValidationPopup: true))
                return;

            DialogResult = true;
            Close();
        }
    }
}
