using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Markup;
using MsfsModOrganizer.Services;

namespace MsfsModOrganizer
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : System.Windows.Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            DispatcherUnhandledException += (_, args) =>
            {
                System.Windows.MessageBox.Show(
                    $"Unexpected UI error:\n\n{args.Exception.Message}",
                    "HangarSort Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                args.Handled = true;
            };

            base.OnStartup(e);

            var settingsManager = new SettingsManager();
            ApplyTheme(settingsManager.Current.Theme);
        }

        public static void ApplyTheme(string themeName)
        {
            try
            {
                string themeFileName = themeName.ToLowerInvariant() == "light" ? "Light.xaml" : "Dark.xaml";
                string themesDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Themes");
                string themeFilePath = Path.Combine(themesDir, themeFileName);

                ResourceDictionary newThemeDict;

                if (File.Exists(themeFilePath))
                {
                    using var fs = new FileStream(themeFilePath, FileMode.Open, FileAccess.Read);
                    newThemeDict = (ResourceDictionary)XamlReader.Load(fs);
                }
                else
                {
                    var packUri = new Uri($"/Themes/{themeFileName}", UriKind.Relative);
                    newThemeDict = new ResourceDictionary { Source = packUri };
                }

                var mergedDicts = Current.Resources.MergedDictionaries;

                ResourceDictionary? existingThemeDict = mergedDicts.FirstOrDefault(d => d.Contains("BrandAvionicsDark"));
                if (existingThemeDict != null)
                {
                    int index = mergedDicts.IndexOf(existingThemeDict);
                    mergedDicts[index] = newThemeDict;
                }
                else
                {
                    mergedDicts.Insert(0, newThemeDict);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error applying theme: {ex.Message}");
            }
        }
    }
}
