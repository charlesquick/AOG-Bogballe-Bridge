using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace AOGBogballeBridge
{
    public partial class MainWindow : Window
    {
        private const string MinimalPositionRegistryPath = @"Software\AOGBogballeBridge";
        private const string MinimalTextSizeRegistryValue = "MinimalTextSize";
        private const string UserGuideUrl = "https://github.com/charlesquick/AOG-Bogballe-Bridge#readme";
        private Rect _restoreBounds;
        private WindowState _restoreState;
        private WindowStyle _restoreStyle;
        private ResizeMode _restoreResizeMode;
        private SizeToContent _restoreSizeToContent;
        private double _restoreMinWidth;
        private double _restoreMinHeight;
        private bool _restoreTopmost;
        private bool _isMinimalDisplay;
        private bool _isClosingAfterLogFlush;

        public MainWindow()
        {
            InitializeComponent();
            ConfigureMinimalLayout();
            SetMinimalTextSize(ReadMinimalTextSize(), save: false);
            DataContext = new MainViewModel();
        }

        private void ConfigureMinimalLayout()
        {
            foreach (UIElement element in MinimalLayout.Children)
            {
                if (element is StackPanel panel)
                {
                    int column = Grid.GetColumn(panel);
                    panel.Margin = new Thickness(column == 0 ? 4 : 0, 0, 6, 0);

                    if (panel.Children[0] is TextBlock label)
                        label.FontSize = 9;
                    if (panel.Children[1] is TextBlock value)
                    {
                        value.FontSize = 17;
                        value.Margin = new Thickness(4, 0, 0, 0);
                    }
                }
                else if (element is Button button)
                {
                    button.Padding = new Thickness(6, 2, 6, 2);
                    button.Margin = new Thickness(4, 0, 4, 0);
                }
            }
        }

        private void MinimalTextSize_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem { Tag: string size })
                SetMinimalTextSize(size, save: true);
        }

        private void SetMinimalTextSize(string size, bool save)
        {
            double scale = size switch
            {
                "Small" => 2,
                "Medium" => 2.5,
                _ => 3
            };
            MinimalScale.ScaleX = scale;
            MinimalScale.ScaleY = scale;

            SmallMinimalTextSize.IsChecked = size == "Small";
            MediumMinimalTextSize.IsChecked = size == "Medium";
            LargeMinimalTextSize.IsChecked = size == "Large";

            if (!save)
                return;

            using RegistryKey? key = Registry.CurrentUser.CreateSubKey(MinimalPositionRegistryPath, writable: true);
            if (key == null)
                throw new InvalidOperationException("Could not open the registry key to save the minimal display text size.");

            key.SetValue(MinimalTextSizeRegistryValue, size, RegistryValueKind.String);
        }

        private static string ReadMinimalTextSize()
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(MinimalPositionRegistryPath);
            string? size = key?.GetValue(MinimalTextSizeRegistryValue) as string;
            return size is "Small" or "Medium" or "Large" ? size : "Large";
        }

        private void ShowMinimalDisplay(object sender, RoutedEventArgs e)
        {
            if (_isMinimalDisplay)
                return;

            _restoreBounds = RestoreBounds;
            _restoreState = WindowState;
            _restoreStyle = WindowStyle;
            _restoreResizeMode = ResizeMode;
            _restoreSizeToContent = SizeToContent;
            _restoreMinWidth = MinWidth;
            _restoreMinHeight = MinHeight;
            _restoreTopmost = Topmost;

            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            MinWidth = 0;
            MinHeight = 0;
            SizeToContent = SizeToContent.WidthAndHeight;
            FullLayout.Visibility = Visibility.Collapsed;
            MinimalLayout.Visibility = Visibility.Visible;

            if (TryReadMinimalPosition(out double left, out double top))
            {
                Left = left;
                Top = top;
            }
            else
            {
                Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
                Top = (SystemParameters.PrimaryScreenHeight - Height) / 2;
            }

            _isMinimalDisplay = true;
        }

        private void ShowFullDisplay(object sender, RoutedEventArgs e)
        {
            if (!_isMinimalDisplay)
                return;

            WindowState = WindowState.Normal;
            WindowStyle = _restoreStyle;
            ResizeMode = _restoreResizeMode;
            Topmost = _restoreTopmost;
            MinWidth = _restoreMinWidth;
            MinHeight = _restoreMinHeight;
            SizeToContent = _restoreSizeToContent;
            Left = _restoreBounds.Left;
            Top = _restoreBounds.Top;
            Width = _restoreBounds.Width;
            Height = _restoreBounds.Height;
            MinimalLayout.Visibility = Visibility.Collapsed;
            FullLayout.Visibility = Visibility.Visible;
            WindowState = _restoreState;
            _isMinimalDisplay = false;
        }

        private void StartAsAppliedLogging_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is not MainViewModel viewModel || viewModel.IsAsAppliedLogging)
                return;

            if (MessageBox.Show(
                    this,
                    "The CSV records GPS samples, section states, requested target rates, and the calibrator's reported set rate. The calibrator value is a set-value readback, not a measurement of fertilizer physically delivered. Continue?",
                    "Start operational recording",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information) != MessageBoxResult.Yes)
                return;

            SaveFileDialog dialog = new()
            {
                Title = "Save operational as-applied CSV",
                Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                DefaultExt = ".csv",
                AddExtension = true,
                FileName = $"AOG-Bogballe-as-applied-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
                OverwritePrompt = true
            };
            if (dialog.ShowDialog(this) == true)
                viewModel.StartAsAppliedLogging(dialog.FileName);
        }

        private async void StopAsAppliedLogging_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is MainViewModel viewModel)
                await viewModel.StopAsAppliedLoggingAsync();
        }

        private async void ExportOperationalData_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem { Tag: string format })
                return;

            OpenFileDialog sourceDialog = new()
            {
                Title = "Select an operational as-applied CSV",
                Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = false
            };
            if (sourceDialog.ShowDialog(this) != true)
                return;

            bool isShapefile = format == "Shapefile";
            SaveFileDialog destinationDialog = new()
            {
                Title = isShapefile ? "Export operational points to Shapefile" : "Export operational points to GeoPackage",
                Filter = isShapefile ? "ESRI Shapefile (*.shp)|*.shp" : "GeoPackage (*.gpkg)|*.gpkg",
                DefaultExt = isShapefile ? ".shp" : ".gpkg",
                AddExtension = true,
                FileName = Path.GetFileNameWithoutExtension(sourceDialog.FileName) + (isShapefile ? ".shp" : ".gpkg"),
                OverwritePrompt = true
            };
            if (destinationDialog.ShowDialog(this) != true)
                return;

            string destinationPath = destinationDialog.FileName;
            if (isShapefile)
            {
                ShapefileExportOptionsWindow optionsWindow = new() { Owner = this };
                if (optionsWindow.ShowDialog() != true)
                    return;

                if (optionsWindow.CreateContainingFolder)
                {
                    string destinationDirectory = Path.GetDirectoryName(Path.GetFullPath(destinationPath))!;
                    string shapefileName = Path.GetFileName(destinationPath);
                    string folderName = Path.GetFileNameWithoutExtension(destinationPath);
                    destinationPath = Path.Combine(destinationDirectory, folderName, shapefileName);
                }

                string basePath = Path.ChangeExtension(destinationPath, null);
                string[] existingFiles = new[] { ".shp", ".shx", ".dbf", ".prj", ".cpg", ".txt" }
                    .Select(extension => basePath + extension)
                    .Where(File.Exists)
                    .ToArray();
                if (existingFiles.Length > 0 && MessageBox.Show(
                        this,
                        "Some files in the selected Shapefile set already exist and will be replaced. Continue?",
                        "Confirm Shapefile export",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Warning) != MessageBoxResult.Yes)
                    return;
            }

            try
            {
                int featureCount = await Task.Run(() => isShapefile
                    ? AsAppliedGeoExporter.ExportCsvToShapefile(sourceDialog.FileName, destinationPath)
                    : AsAppliedGeoExporter.ExportCsvToGeoPackage(sourceDialog.FileName, destinationPath));
                MessageBox.Show(
                    this,
                    $"Exported {featureCount} operational GPS points to {destinationPath}.",
                    "GIS export complete",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (IOException ex)
            {
                MessageBox.Show(this, $"Export failed: {ex.Message}", "GIS export", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (UnauthorizedAccessException ex)
            {
                MessageBox.Show(this, $"Export failed: {ex.Message}", "GIS export", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (DllNotFoundException ex)
            {
                MessageBox.Show(this, $"GeoPackage export is unavailable on this Windows installation: {ex.Message}", "GIS export", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (EntryPointNotFoundException ex)
            {
                MessageBox.Show(this, $"GeoPackage export is unavailable on this Windows installation: {ex.Message}", "GIS export", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void RequestCalibratorReadback_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is MainViewModel viewModel)
                viewModel.RequestCalibratorReadback();
        }

        private void ShowQgisGuide_Click(object sender, RoutedEventArgs e)
        {
            MessageBox.Show(
                this,
                "1. In Tools, choose Export operational CSV to Shapefile and select your recorded CSV.\n" +
                "2. Choose a destination name ending in .shp. The default option creates a same-named folder for the .shp, .shx, .dbf, .prj, .cpg and .txt files; you can turn this off to save them in the selected folder. Keep the files together.\n" +
                "3. In QGIS, choose Layer > Add Layer > Add Vector Layer, browse to the .shp file and select Add. You can also drag the .shp file into QGIS.\n\n" +
                "The layer contains GPS point samples and state-change snapshots in WGS 84 (EPSG:4326).",
                "QGIS Shapefile guide",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }

        private void OpenUserGuide_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo(UserGuideUrl) { UseShellExecute = true });
            }
            catch (Win32Exception ex)
            {
                MessageBox.Show(this, $"Could not open the user guide: {ex.Message}", "Help", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(this, $"Could not open the user guide: {ex.Message}", "Help", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void MainWindow_Closing(object? sender, CancelEventArgs e)
        {
            if (_isClosingAfterLogFlush || DataContext is not MainViewModel viewModel || !viewModel.IsAsAppliedLogging)
                return;

            e.Cancel = true;
            await viewModel.StopAsAppliedLoggingAsync();
            _isClosingAfterLogFlush = true;
            Close();
        }

        private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (_isMinimalDisplay && e.Key == Key.Escape)
            {
                ShowFullDisplay(sender, e);
                e.Handled = true;
            }
        }

        private void MinimalLayout_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
                return;

            double originalLeft = Left;
            double originalTop = Top;
            DragMove();
            if (_isMinimalDisplay && (Left != originalLeft || Top != originalTop))
                SaveMinimalPosition();
        }

        private static bool TryReadMinimalPosition(out double left, out double top)
        {
            left = 0;
            top = 0;
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(MinimalPositionRegistryPath);
            if (key == null)
                return false;

            return TryReadCoordinate(key.GetValue("MinimalLeft"), out left)
                && TryReadCoordinate(key.GetValue("MinimalTop"), out top);
        }

        private static bool TryReadCoordinate(object? value, out double coordinate)
        {
            coordinate = 0;
            return value is string text
                && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out coordinate)
                && double.IsFinite(coordinate);
        }

        private void SaveMinimalPosition()
        {
            using RegistryKey? key = Registry.CurrentUser.CreateSubKey(MinimalPositionRegistryPath, writable: true);
            if (key == null)
                throw new InvalidOperationException("Could not open the registry key to save the minimal display position.");

            key.SetValue("MinimalLeft", Left.ToString("R", CultureInfo.InvariantCulture), RegistryValueKind.String);
            key.SetValue("MinimalTop", Top.ToString("R", CultureInfo.InvariantCulture), RegistryValueKind.String);
        }
    }
}
