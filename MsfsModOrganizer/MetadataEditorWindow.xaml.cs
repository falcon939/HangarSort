using System.Windows;
using MsfsModOrganizer.ViewModels;

namespace MsfsModOrganizer
{
    public partial class MetadataEditorWindow : Window
    {
        public MetadataEditorWindow(MetadataEditorViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is MetadataEditorViewModel vm)
            {
                vm.Save();
                DialogResult = true;
                Close();
            }
        }
    }
}
