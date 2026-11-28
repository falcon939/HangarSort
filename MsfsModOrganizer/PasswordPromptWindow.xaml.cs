using System.Windows;

namespace MsfsModOrganizer
{
    public partial class PasswordPromptWindow : Window
    {
        public string Password => PasswordInput.Password;

        public PasswordPromptWindow(string archiveName)
        {
            InitializeComponent();
            MessageText.Text = $"The archive '{archiveName}' is password protected. Please enter the password to extract it.";
            PasswordInput.Focus();
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }
    }
}
