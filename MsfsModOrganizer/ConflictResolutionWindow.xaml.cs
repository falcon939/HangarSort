using System.Windows;
using MsfsModOrganizer.Models;
using MsfsModOrganizer.ViewModels;
using WpfButton = System.Windows.Controls.Button;
using WpfMessageBox = System.Windows.MessageBox;

namespace MsfsModOrganizer
{
    public partial class ConflictResolutionWindow : Window
    {
        public ConflictResolutionWindow(ConflictResolutionViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
        }

        private void Apply_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is ConflictResolutionViewModel vm)
            {
                vm.ApplyResolution();
                DialogResult = true;
                Close();
            }
        }

        private void DeleteThisMod_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is not ConflictResolutionViewModel vm) return;

            string prompt = vm.IsBatchMode
                ? $"Permanently delete all {vm.TargetMods.Count} selected mods from your source directory?\n\nThis action cannot be undone."
                : $"Permanently delete '{vm.Mod.Name}' (v{vm.Mod.PackageVersion}) from your source directory?\n\n{vm.Mod.Path}\n\nThis action cannot be undone.";

            var confirm = WpfMessageBox.Show(
                prompt,
                "Confirm Delete from Source",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (confirm == MessageBoxResult.Yes && vm.DeleteThisModFromSource())
            {
                DialogResult = true;
                Close();
            }
        }

        private void DeleteOtherSourceMod_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is not ConflictResolutionViewModel vm) return;
            if (sender is not WpfButton { Tag: Mod otherMod }) return;

            var confirm = WpfMessageBox.Show(
                $"Permanently delete conflicting mod '{otherMod.Name}' (v{otherMod.PackageVersion}) from your source directory?\n\n{otherMod.Path}\n\nThis action cannot be undone.",
                "Confirm Delete from Source",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (confirm == MessageBoxResult.Yes && vm.DeleteOtherSourceMod(otherMod))
            {
                // If deleting the other mod completely resolved this mod's conflict, close immediately
                if (!vm.Mod.IsConflict)
                {
                    DialogResult = true;
                    Close();
                }
            }
        }
    }
}
