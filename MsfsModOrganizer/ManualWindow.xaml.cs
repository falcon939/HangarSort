using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace MsfsModOrganizer
{
    public partial class ManualWindow : Window
    {
        private int _activeChapterIndex;

        private static readonly (string Title, string Subtitle)[] Chapters =
        {
            ("Quick Start & Workspace Overview",
             "How HangarSort organizes downloads, stores your library, and links addons into MSFS without duplicating files."),
            ("Tags, Country Flags & Status Badges",
             "Understand status pills, colored category tags, compact multi-ICAO badges, and aircraft model labels."),
            ("Built-In Community Linker & Presets",
             "Activate addons via zero-admin NTFS junctions, toggle whole regions, and switch saved flying presets."),
            ("Scenery Folders & World Explorer Map",
             "Customize Country/State folders with live preview and explore installed airports on an interactive map."),
            ("Conflicts, Package Health & Metadata",
             "Resolve airport collisions, mark GSX/fix overlays, edit metadata, and rebuild corrupt layout.json files."),
            ("Tools, Scenery Cache, Archives & Shortcuts",
             "Launch MSFS cleanly, clear stale SceneryIndexes cache, manage encrypted passwords, and use quick shortcuts."),
            ("About HangarSort & Open-Source Licenses",
             "Application info, bundled open-source library licenses (MIT, Apache-2.0, LGPL-2.1), and map/data attributions.")
        };

        public ManualWindow(int initialChapter = 0)
        {
            InitializeComponent();
            SelectChapter(initialChapter);
        }

        private StackPanel[] GetChapterPanels() => new[]
        {
            ChapterQuickStart,
            ChapterBadges,
            ChapterLinker,
            ChapterScenery,
            ChapterConflicts,
            ChapterTools,
            ChapterAbout
        };

        private System.Windows.Controls.Button[] GetNavButtons() => new[]
        {
            NavQuickStartBtn,
            NavBadgesBtn,
            NavLinkerBtn,
            NavSceneryBtn,
            NavConflictsBtn,
            NavToolsBtn,
            NavAboutBtn
        };

        public void SelectChapter(int index)
        {
            var panels = GetChapterPanels();
            if (panels.Any(p => p == null)) return;

            _activeChapterIndex = Math.Clamp(index, 0, panels.Length - 1);

            // Clear active search filter when explicitly picking a chapter
            if (!string.IsNullOrEmpty(GuideSearchTextBox?.Text))
            {
                GuideSearchTextBox.Text = string.Empty;
            }

            ApplyChapterVisibility();
        }

        private void ApplyChapterVisibility()
        {
            var panels = GetChapterPanels();
            var buttons = GetNavButtons();

            NoSearchResultsPanel.Visibility = Visibility.Collapsed;

            for (int i = 0; i < panels.Length; i++)
            {
                bool active = (i == _activeChapterIndex);
                panels[i].Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                buttons[i].Tag = active;

                foreach (var child in panels[i].Children.OfType<UIElement>())
                {
                    child.Visibility = Visibility.Visible;
                }
            }

            ChapterTitleText.Text = Chapters[_activeChapterIndex].Title;
            ChapterSubtitleText.Text = Chapters[_activeChapterIndex].Subtitle;
            ChapterCounterText.Text = $"Chapter {_activeChapterIndex + 1} of {Chapters.Length}";

            PrevChapterButton.IsEnabled = _activeChapterIndex > 0;
            NextChapterButton.IsEnabled = _activeChapterIndex < Chapters.Length - 1;

            GuideScrollViewer?.ScrollToTop();
        }

        private void NavChapter_Click(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.Button btn &&
                int.TryParse(btn.CommandParameter?.ToString(), out int idx))
            {
                SelectChapter(idx);
            }
        }

        private void PrevChapter_Click(object sender, RoutedEventArgs e)
        {
            if (_activeChapterIndex > 0)
                SelectChapter(_activeChapterIndex - 1);
        }

        private void NextChapter_Click(object sender, RoutedEventArgs e)
        {
            if (_activeChapterIndex < Chapters.Length - 1)
                SelectChapter(_activeChapterIndex + 1);
        }

        private void GuideSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            var query = GuideSearchTextBox?.Text?.Trim() ?? string.Empty;
            if (ClearSearchButton != null)
            {
                ClearSearchButton.Visibility = string.IsNullOrEmpty(query) ? Visibility.Collapsed : Visibility.Visible;
            }

            if (string.IsNullOrEmpty(query))
            {
                ApplyChapterVisibility();
                return;
            }

            var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var panels = GetChapterPanels();
            var buttons = GetNavButtons();
            int totalMatches = 0;

            for (int i = 0; i < panels.Length; i++)
            {
                buttons[i].Tag = false;
                int chapterMatches = 0;

                foreach (var card in panels[i].Children.OfType<Border>())
                {
                    string searchable = ExtractSearchableText(card);
                    bool matched = terms.All(t => searchable.Contains(t, StringComparison.OrdinalIgnoreCase));
                    card.Visibility = matched ? Visibility.Visible : Visibility.Collapsed;
                    if (matched) chapterMatches++;
                }

                panels[i].Visibility = chapterMatches > 0 ? Visibility.Visible : Visibility.Collapsed;
                totalMatches += chapterMatches;
            }

            NoSearchResultsPanel.Visibility = totalMatches == 0 ? Visibility.Visible : Visibility.Collapsed;
            ChapterTitleText.Text = $"Search Results for \"{query}\"";
            ChapterSubtitleText.Text = totalMatches == 0
                ? "No guide cards matched your query."
                : $"Showing {totalMatches} matching topic card{(totalMatches == 1 ? "" : "s")} across all chapters.";
            ChapterCounterText.Text = $"{totalMatches} match{(totalMatches == 1 ? "" : "es")}";

            PrevChapterButton.IsEnabled = false;
            NextChapterButton.IsEnabled = false;
            GuideScrollViewer?.ScrollToTop();
        }

        private void ClearSearch_Click(object sender, RoutedEventArgs e)
        {
            GuideSearchTextBox.Text = string.Empty;
            GuideSearchTextBox.Focus();
        }

        private static string ExtractSearchableText(DependencyObject root)
        {
            var parts = new List<string>();
            CollectText(root, parts);
            return string.Join(" ", parts);
        }

        private static void CollectText(DependencyObject obj, List<string> parts)
        {
            if (obj is FrameworkElement fe && fe.Tag is string tag && !string.IsNullOrWhiteSpace(tag))
            {
                parts.Add(tag);
            }

            if (obj is TextBlock tb)
            {
                if (!string.IsNullOrWhiteSpace(tb.Text))
                {
                    parts.Add(tb.Text);
                }
                foreach (var inline in tb.Inlines)
                {
                    if (inline is Run run && !string.IsNullOrWhiteSpace(run.Text))
                    {
                        parts.Add(run.Text);
                    }
                }
                return;
            }

            foreach (var child in LogicalTreeHelper.GetChildren(obj))
            {
                if (child is DependencyObject dep)
                {
                    CollectText(dep, parts);
                }
            }
        }

        private void OpenNotices_Click(object sender, RoutedEventArgs e)
        {
            var noticesPath = System.IO.Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.txt");
            if (System.IO.File.Exists(noticesPath))
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = noticesPath,
                        UseShellExecute = true
                    });
                    return;
                }
                catch { }
            }

            System.Windows.MessageBox.Show(
                "THIRD-PARTY-NOTICES.txt was not found in the application directory.\n\nAll included libraries and license summaries are listed directly on this page.",
                "License Notices",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
        }
    }
}
