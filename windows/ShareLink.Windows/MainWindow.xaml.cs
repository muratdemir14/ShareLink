using Microsoft.Win32;
using System.IO;
using System.Collections.ObjectModel;
using System.Windows;

namespace ShareLink.Windows;

public partial class MainWindow : Window
{
    private readonly LanDiscoveryService _discovery = new();
    private readonly ObservableCollection<DiscoveredDevice> _devices = new();
    private LanTransferServer? _transferServer;
    private string[] _selectedFiles = [];
    private readonly ObservableCollection<string> _history = new();

    public MainWindow()
    {
        InitializeComponent();
        DevicePicker.ItemsSource = _devices;
        TransferHistory.ItemsSource = _history;
        _discovery.DevicesChanged += devices => Dispatcher.Invoke(() =>
        {
            _devices.Clear();
            foreach (var device in devices.OrderByDescending(d => d.LastSeen))
                _devices.Add(device);
            DeviceStatus.Text = _devices.Count == 0
                ? "No devices discovered yet"
                : $"{_devices.Count} device(s) available";
        });
        Closed += async (_, _) => await StopSharingAsync();
    }

    private void ChooseFiles_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Choose files to send", Multiselect = true, CheckFileExists = true };
        if (dialog.ShowDialog(this) == true)
        {
            _selectedFiles = dialog.FileNames;
            SelectedFiles.Text = string.Join(Environment.NewLine, _selectedFiles.Select(Path.GetFileName));
        }
    }

    private async void Visibility_Click(object sender, RoutedEventArgs e)
    {
        if (_transferServer is not null)
        {
            await StopSharingAsync();
            return;
        }

        string receivePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ShareLink");
        _transferServer = new LanTransferServer(receivePath);
        _transferServer.ApprovalRequested += offer => Dispatcher.InvokeAsync(() =>
            MessageBox.Show(this,
                $"{offer.SenderName} wants to send {offer.FileName} ({FormatBytes(offer.Size)}).\n\nAccept this file?",
                "Incoming ShareLink transfer", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes).Task;
        _transferServer.TransferCompleted += (file, offer) => Dispatcher.Invoke(() =>
            MessageBox.Show(this, $"Received {offer.FileName}.\nSaved to: {file}",
                "ShareLink transfer complete", MessageBoxButton.OK, MessageBoxImage.Information));

        try
        {
            _transferServer.Start();
            await _discovery.StartAsync();
            VisibilityButton.Content = "Disable visibility";
            VisibilityStatus.Text = "Visible on this Wi-Fi session";
        }
        catch (Exception ex)
        {
            await StopSharingAsync();
            MessageBox.Show(this, ex.Message, "Could not enable visibility", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task StopSharingAsync()
    {
        await _discovery.StopAsync();
        if (_transferServer is not null)
        {
            await _transferServer.DisposeAsync();
            _transferServer = null;
        }
        if (IsLoaded)
        {
            VisibilityButton.Content = "Enable visibility";
            VisibilityStatus.Text = "This device is hidden";
        }
    }

    private async void SendFiles_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedFiles.Length == 0)
        {
            MessageBox.Show(this, "Choose at least one file first.", "ShareLink", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (DevicePicker.SelectedItem is not DiscoveredDevice device)
        {
            MessageBox.Show(this, "Choose a nearby device first.", "ShareLink", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        TransferProgress.Value = 0;
        TransferStatus.Text = "Preparing transfer…";
        try
        {
            SendFilesButtonState(true);
            long totalBytes = _selectedFiles.Sum(file => new FileInfo(file).Length);
            long completedBytes = 0;
            foreach (string file in _selectedFiles)
            {
                long fileLength = new FileInfo(file).Length;
                var progress = new Progress<(long Sent, long Total)>(value =>
                {
                    long overall = completedBytes + value.Sent;
                    TransferProgress.Value = totalBytes == 0 ? 100 : overall * 100d / totalBytes;
                    TransferStatus.Text = $"Sending {Path.GetFileName(file)} · {FormatBytes(value.Sent)} / {FormatBytes(value.Total)}";
                });
                bool sent = await LanTransferServer.SendAsync(device.Address, device.Port,
                    Environment.MachineName, file, progress);
                if (!sent)
                {
                    TransferStatus.Text = $"Rejected or failed · {Path.GetFileName(file)}";
                    MessageBox.Show(this, $"{Path.GetFileName(file)} was rejected or the transfer failed.",
                        "ShareLink", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                completedBytes += fileLength;
                _history.Insert(0, $"Sent · {Path.GetFileName(file)} · {FormatBytes(fileLength)}");
                EmptyHistory.Visibility = Visibility.Collapsed;
            }
            TransferProgress.Value = 100;
            TransferStatus.Text = $"Completed · {_selectedFiles.Length} file(s) sent";
            MessageBox.Show(this, "All selected files were transferred successfully.",
                "ShareLink", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            TransferStatus.Text = $"Transfer failed · {ex.Message}";
            MessageBox.Show(this, ex.Message, "Transfer failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { SendFilesButtonState(false); }
    }

    private void SendFilesButtonState(bool sending)\n    {\n        TransferProgress.IsIndeterminate = sending && TransferProgress.Value == 0;\n        TransferStatus.Opacity = sending ? 1 : 0.85;\n    }\n\n    private static string FormatBytes(long bytes) =>
        bytes < 1024 ? $"{bytes} B" :
        bytes < 1024 * 1024 ? $"{bytes / 1024d:0.0} KB" :
        bytes < 1024L * 1024 * 1024 ? $"{bytes / (1024d * 1024):0.0} MB" :
        $"{bytes / (1024d * 1024 * 1024):0.00} GB";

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
        PageSubtitle.Text = "Incoming and outgoing LAN transfers. Recent completed transfers are shown below.";
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        PageTitle.Text = "Settings";
        PageSubtitle.Text = "ShareLink 1.0.0 · Open source under the MIT License.";
    }
}
