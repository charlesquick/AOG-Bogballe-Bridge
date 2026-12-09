using System.Windows;

namespace AOGBogballeBridge
{
    public partial class ShapefileExportOptionsWindow : Window
    {
        public bool CreateContainingFolder => CreateContainingFolderCheckBox.IsChecked == true;

        public ShapefileExportOptionsWindow()
        {
            InitializeComponent();
        }

        private void Export_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
        }
    }
}