using System.Collections.Generic;
using System.Linq;
using System.Windows;
using MsfsModOrganizer.Models;

namespace MsfsModOrganizer
{
    public class DryRunPreviewRow
    {
        public string PlannedAction { get; init; } = string.Empty;
        public string ModName { get; init; } = string.Empty;
        public string Version { get; init; } = string.Empty;
        public string Category { get; init; } = string.Empty;
        public string DestinationOrReason { get; init; } = string.Empty;
    }

    public partial class DryRunWindow : Window
    {
        public bool ExecuteRequested { get; private set; }

        public DryRunWindow(IReadOnlyList<Mod> mods)
        {
            InitializeComponent();

            var rows = new List<DryRunPreviewRow>();
            int moveCount = 0;
            int updateCount = 0;
            int replaceCount = 0;
            int skipCount = 0;

            foreach (var mod in mods)
            {
                if (mod.CanMove)
                {
                    moveCount++;
                    string action = "Move";
                    if (mod.Resolution == ConflictResolution.ReplaceTarget)
                    {
                        action = "Replace Target";
                        replaceCount++;
                    }
                    else if (mod.IsUpdate)
                    {
                        action = "Update";
                        updateCount++;
                    }
                    else if (mod.HasSameVersion)
                    {
                        action = "Reinstall";
                    }
                    else if (mod.Resolution == ConflictResolution.InstallAnyway)
                    {
                        action = "Keep Both";
                    }

                    rows.Add(new DryRunPreviewRow
                    {
                        PlannedAction = action,
                        ModName = mod.Name,
                        Version = mod.PackageVersion,
                        Category = mod.Category,
                        DestinationOrReason = mod.TargetPath
                    });
                }
                else
                {
                    skipCount++;
                    rows.Add(new DryRunPreviewRow
                    {
                        PlannedAction = mod.IsSkipped ? "Skip (User)" : "Skip (Conflict)",
                        ModName = mod.Name,
                        Version = mod.PackageVersion,
                        Category = mod.Category,
                        DestinationOrReason = mod.StatusSummary
                    });
                }
            }

            SummaryHeadline.Text = $"{moveCount} mod(s) will be organized & moved";
            SummarySubtext.Text = $"{updateCount} update(s)  •  {replaceCount} target replacement(s)  •  {skipCount} mod(s) left untouched in Source";
            ExecuteNowButton.IsEnabled = moveCount > 0;
            PreviewGrid.ItemsSource = rows;
        }

        private void ExecuteNow_Click(object sender, RoutedEventArgs e)
        {
            ExecuteRequested = true;
            DialogResult = true;
            Close();
        }
    }
}
