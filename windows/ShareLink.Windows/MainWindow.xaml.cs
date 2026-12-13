using Microsoft.Win32;
using System.IO;
using System.Windows;

namespace ShareLink.Windows;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    private void ChooseFiles_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Choose files to send", Multiselect = true, CheckFileExists = true };
        if (dialog.ShowDialog(this) == true)
            SelectedFiles.Text = string.Join(Environment.NewLine, dialog.FileNames.Select(Path.GetFileName));
    }

    private void Overview_Click(object sender, RoutedEventArgs e)
    {
        PageTitle.Text = "Share files, simply.";
        PageSubtitle.Text = "Send files directly between devices on your local Wi-Fi.";
    }

    private void Devices_Click(object sender, RoutedEventArgs e)
    {
        PageTitle.Text = "Nearby devices";
        PageSubtitle.Text = "Only devices with visibility enabled can be discovered.";
    }

    private void Transfers_Click(object sender, RoutedEventArgs e)
    {
        PageTitle.Text = "Transfers";
        PageSubtitle.Text = "Your incoming and outgoing transfers will appear here.";
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        PageTitle.Text = "Settings";
        PageSubtitle.Text = "ShareLink 1.0.0 · Open source under the MIT License.";
    }
}
