using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MsfsModOrganizer
{
    public class BindingProxy : Freezable
    {
        protected override Freezable CreateInstanceCore() => new BindingProxy();

        public object Data
        {
            get => GetValue(DataProperty);
            set => SetValue(DataProperty, value);
        }

        public static readonly DependencyProperty DataProperty =
            DependencyProperty.Register("Data", typeof(object), typeof(BindingProxy), new PropertyMetadata(null));
    }

    public class InverseBoolToVisConverter : IValueConverter
    {
        public static InverseBoolToVisConverter Instance = new();
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool b) return b ? Visibility.Collapsed : Visibility.Visible;
            return Visibility.Visible;
        }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
    }

    public class CountToVisibilityConverter : IValueConverter
    {
        public static CountToVisibilityConverter Instance = new();
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is int count) return count > 0 ? Visibility.Visible : Visibility.Collapsed;
            return Visibility.Collapsed;
        }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
    }

    /// <summary>
    /// Loads mod thumbnail images into memory with CacheOption.OnLoad so disk files are never locked during moves/deletes.
    /// </summary>
    public class SafeThumbnailConverter : IValueConverter
    {
        public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is not string path || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return null;

            try
            {
                var bitmap = new BitmapImage();
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                if (stream.Length > 350_000)
                {
                    bitmap.DecodePixelWidth = 560;
                }
                bitmap.StreamSource = stream;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
            catch
            {
                return null;
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
    }

    public class FileNameOnlyConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is string path && !string.IsNullOrWhiteSpace(path))
            {
                var name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                return string.IsNullOrEmpty(name) ? path : name;
            }
            return "Not configured";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotImplementedException();
    }

    /// <summary>
    /// Attached property that renders crisp, locally cached 40px country flag PNG icons on WPF Images
    /// (since Windows Segoe UI Emoji intentionally omits country flags).
    /// Safe for DataGrid row recycling and completely non-blocking on the UI thread.
    /// </summary>
    public static class CountryFlagAssist
    {
        private static readonly HttpClient FlagHttpClient = CreateFlagHttpClient();
        private static readonly Dictionary<string, BitmapSource> MemoryCache = new(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, Task<BitmapSource?>> InFlight = new(StringComparer.OrdinalIgnoreCase);
        private static readonly object CacheLock = new();

        private static readonly string DiskCacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".msfs_mod_organizer", "flags");

        public static readonly DependencyProperty CountryCodeProperty =
            DependencyProperty.RegisterAttached(
                "CountryCode",
                typeof(string),
                typeof(CountryFlagAssist),
                new PropertyMetadata(null, OnCountryCodeChanged));

        public static string? GetCountryCode(DependencyObject obj) => (string?)obj.GetValue(CountryCodeProperty);
        public static void SetCountryCode(DependencyObject obj, string? value) => obj.SetValue(CountryCodeProperty, value);

        public static string BuildFlagUrl(string iso2Code) =>
            $"https://flagcdn.com/w40/{iso2Code.Trim().ToLowerInvariant()}.png";

        private static HttpClient CreateFlagHttpClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("HangarSort/1.5 (Windows Desktop MSFS Addon Organizer)");
            return client;
        }

        private static void OnCountryCodeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not System.Windows.Controls.Image img) return;

            var code = (e.NewValue as string)?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(code) || code.Length != 2)
            {
                img.Source = null;
                img.Visibility = Visibility.Collapsed;
                return;
            }

            BitmapSource? cached;
            lock (CacheLock)
            {
                MemoryCache.TryGetValue(code, out cached);
            }

            if (cached != null)
            {
                img.Source = cached;
                img.Visibility = Visibility.Visible;
                return;
            }

            // Clear stale recycled image immediately while loading asynchronously
            img.Source = null;
            img.Visibility = Visibility.Collapsed;
            _ = LoadFlagIntoImageAsync(img, code);
        }

        private static async Task LoadFlagIntoImageAsync(System.Windows.Controls.Image img, string code)
        {
            var bmp = await GetOrFetchFlagAsync(code).ConfigureAwait(false);
            if (bmp == null) return;

            _ = img.Dispatcher.BeginInvoke(new Action(() =>
            {
                // Guard against DataGrid row recycling changing CountryCode while fetch was in flight
                var current = GetCountryCode(img)?.Trim().ToLowerInvariant();
                if (string.Equals(current, code, StringComparison.Ordinal))
                {
                    img.Source = bmp;
                    img.Visibility = Visibility.Visible;
                }
            }));
        }

        private static Task<BitmapSource?> GetOrFetchFlagAsync(string code)
        {
            return InFlight.GetOrAdd(code, c => FetchFlagCoreAsync(c));
        }

        private static async Task<BitmapSource?> FetchFlagCoreAsync(string code)
        {
            try
            {
                string diskPath = Path.Combine(DiskCacheDir, $"{code}.png");
                byte[]? bytes = null;

                if (File.Exists(diskPath))
                {
                    try { bytes = await File.ReadAllBytesAsync(diskPath).ConfigureAwait(false); } catch { }
                }

                if (bytes == null || bytes.Length == 0)
                {
                    bytes = await FlagHttpClient.GetByteArrayAsync(BuildFlagUrl(code)).ConfigureAwait(false);
                    if (bytes != null && bytes.Length > 0)
                    {
                        try
                        {
                            Directory.CreateDirectory(DiskCacheDir);
                            await File.WriteAllBytesAsync(diskPath, bytes).ConfigureAwait(false);
                        }
                        catch { }
                    }
                }

                if (bytes == null || bytes.Length == 0) return null;

                using var ms = new MemoryStream(bytes);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();

                lock (CacheLock)
                {
                    MemoryCache[code] = bmp;
                }
                return bmp;
            }
            catch
            {
                return null;
            }
            finally
            {
                InFlight.TryRemove(code, out _);
            }
        }
    }
}
