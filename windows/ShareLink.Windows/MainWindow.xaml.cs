using System.IO;
using System.Diagnostics;
using System.Collections.ObjectModel;
using System.Text.Json;
using Forms = System.Windows.Forms;
using System.Windows;
using WpfMessageBox = System.Windows.MessageBox;
using ShareLink.Windows.Transfer;

namespace ShareLink.Windows;

public partial class MainWindow : Window
{
    private LanTransferEngine? _engine;
    private CancellationTokenSource? _sendCancellation;
    private readonly ObservableCollection<LanTransferEngine.NearbyDevice> _devices = new();
    private string[] _selectedFiles = [];
    private readonly ObservableCollection<string> _history = new();
    private Forms.NotifyIcon? _trayNotification;
    private int _lastNotifiedProgressBucket = -1;

    public MainWindow()
    {
        InitializeComponent();
        DevicePicker.ItemsSource = _devices;
        TransferHistory.ItemsSource = _history;
        LoadHistory();
        InitializeNotifications();
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized && _sendCancellation is not null)
            {
                if (_trayNotification is not null) _trayNotification.Text = "ShareLink · Transfer continues in background";
            }
        };
        Closed += async (_, _) => { await StopSharingAsync(); _trayNotification?.Dispose(); };
    }

    private void ChooseFiles_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Forms.OpenFileDialog { Title = "Choose files to send", Multiselect = true, CheckFileExists = true };
        if (dialog.ShowDialog() == Forms.DialogResult.OK)
        {
            _selectedFiles = dialog.FileNames;
            SelectedFiles.Text = string.Join(Environment.NewLine, _selectedFiles.Select(Path.GetFileName));
        }
    }

    private async void Visibility_Click(object sender, RoutedEventArgs e)
    {
        if (_engine is not null)
        {
            await StopSharingAsync();
            return;
        }

        string receivePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ShareLink");
        _engine = new LanTransferEngine(receivePath);
        _engine.DeviceFound += device => Dispatcher.Invoke(() =>
        {
            var existing = _devices.FirstOrDefault(d => d.Id == device.Id);
            if (existing is not null) _devices.Remove(existing);
            _devices.Add(device);
            DeviceStatus.Text = $"{_devices.Count} device(s) available";
        });
        _engine.OfferReceived += offer => Dispatcher.InvokeAsync(() =>
        {
            var answer = WpfMessageBox.Show(this,
                $"{offer.SenderName} wants to send {offer.FileName} ({FormatBytes(offer.Size)}).\n\nAccept this file?",
                "Incoming ShareLink transfer", MessageBoxButton.YesNo, MessageBoxImage.Question);
            _engine?.DecideOffer(offer.Id, answer == MessageBoxResult.Yes);
        });
        _engine.TransferCompleted += (file, name) => Dispatcher.Invoke(() =>
        {
            AddHistory($"Received · {name}");
            ShowNotification("File received", name);
            EmptyHistory.Visibility = Visibility.Collapsed;
            TransferStatus.Text = $"Received · {name}";
            WpfMessageBox.Show(this, $"Received {name}.\nSaved to: {file}",
                "ShareLink transfer complete", MessageBoxButton.OK, MessageBoxImage.Information);
        });
        _engine.Error += message => Dispatcher.Invoke(() => TransferStatus.Text = $"Network: {message}");

        try
        {
            _engine.StartVisibility();
            VisibilityButton.Content = "Disable visibility";
            VisibilityStatus.Text = "Visible on this Wi-Fi session";
            TransferStatus.Text = "ShareLink HTTP v1 service is running";
        }
        catch (Exception ex)
        {
            await StopSharingAsync();
            WpfMessageBox.Show(this, ex.Message, "Could not enable visibility", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task StopSharingAsync()
    {
        if (_engine is not null)
        {
            await _engine.DisposeAsync();
            _engine = null;
        }
        _devices.Clear();
        DeviceStatus.Text = "No devices discovered yet";
        if (IsLoaded)
        {
            VisibilityButton.Content = "Enable visibility";
            VisibilityStatus.Text = "This device is hidden";
        }
    }

    private void CancelTransfer_Click(object sender, RoutedEventArgs e)
    {
        _sendCancellation?.Cancel();
        TransferStatus.Text = "Cancelling transfer…";
    }

    private async void SendFiles_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedFiles.Length == 0)
        {
            WpfMessageBox.Show(this, "Choose at least one file first.", "ShareLink", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (DevicePicker.SelectedItem is not LanTransferEngine.NearbyDevice device)
        {
            WpfMessageBox.Show(this, "Choose a nearby device first.", "ShareLink", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        TransferProgress.Value = 0;
        TransferStatus.Text = "Preparing transfer…";
        SendFilesButtonState(true);
        _sendCancellation = new CancellationTokenSource();
        CancelTransferButton.IsEnabled = true;
        var cancellationToken = _sendCancellation.Token;
        try
        {
            long totalBytes = _selectedFiles.Sum(file => new FileInfo(file).Length);
            long completedBytes = 0;
            foreach (string file in _selectedFiles)
            {
                long fileLength = new FileInfo(file).Length;
                var transferClock = Stopwatch.StartNew();
                var progress = new Progress<(long Sent, long Total)>(value =>
                {
                    long overall = completedBytes + value.Sent;
                    TransferProgress.Value = totalBytes == 0 ? 100 : overall * 100d / totalBytes;
                    var bytesPerSecond = value.Sent / Math.Max(transferClock.Elapsed.TotalSeconds, 0.001);
                    TransferStatus.Text = $"Sending {Path.GetFileName(file)} · {FormatBytes(value.Sent)} / {FormatBytes(value.Total)} · {FormatBytes((long)bytesPerSecond)}/s";
                    int bucket = (int)(TransferProgress.Value / 25) * 25;
                    if (bucket > _lastNotifiedProgressBucket && bucket > 0 && bucket < 100)
                    {
                        _lastNotifiedProgressBucket = bucket;
                        ShowNotification("Transfer progress", $"{bucket}% · {Path.GetFileName(file)}");
                    }
                });
                bool sent = await Task.Run(() => _engine?.SendAsync(device, file, progress, cancellationToken) ?? Task.FromResult(false));
                if (!sent)
                {
                    TransferStatus.Text = $"Rejected or expired · {Path.GetFileName(file)}";
                    WpfMessageBox.Show(this, $"{Path.GetFileName(file)} was rejected, expired, or the transfer failed.",
                        "ShareLink", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                completedBytes += fileLength;
                _lastNotifiedProgressBucket = -1;
                AddHistory($"Sent · {Path.GetFileName(file)} · {FormatBytes(fileLength)}");
                ShowNotification("File sent", Path.GetFileName(file));
                EmptyHistory.Visibility = Visibility.Collapsed;
            }
            TransferProgress.Value = 100;
            TransferStatus.Text = $"Completed · {_selectedFiles.Length} file(s) sent";
            WpfMessageBox.Show(this, "All selected files were transferred successfully.",
                "ShareLink", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (OperationCanceledException)
        {
            TransferStatus.Text = "Transfer cancelled";
        }
        catch (Exception ex)
        {
            TransferStatus.Text = $"Transfer failed · {ex.Message}";
            WpfMessageBox.Show(this, ex.Message, "Transfer failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SendFilesButtonState(false);
            CancelTransferButton.IsEnabled = false;
            _sendCancellation?.Dispose();
            _sendCancellation = null;
        }
    }

    private void InitializeNotifications()
    {
        try
        {
            _trayNotification = new Forms.NotifyIcon
            {
                Icon = System.Drawing.SystemIcons.Application,
                Visible = true,
                Text = "ShareLink"
            };
        }
        catch { _trayNotification = null; }
    }

    private void ShowNotification(string title, string message)
    {
        try
        {
            if (_trayNotification is null) return;
            _trayNotification.BalloonTipTitle = title;
            _trayNotification.BalloonTipText = message;
            _trayNotification.BalloonTipIcon = Forms.ToolTipIcon.Info;
            _trayNotification.ShowBalloonTip(5000);
        }
        catch { /* Notification delivery must not interrupt a transfer. */ }
    }

    private string HistoryFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ShareLink", "activity.json");

    private void LoadHistory()
    {
        try
        {
            if (!File.Exists(HistoryFilePath)) return;
            var entries = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(HistoryFilePath)) ?? [];
            foreach (var entry in entries.Take(100)) _history.Add(entry);
            EmptyHistory.Visibility = _history.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch { /* A damaged history file must not prevent the app from starting. */ }
    }

    private void AddHistory(string entry)
    {
        _history.Insert(0, entry);
        while (_history.Count > 100) _history.RemoveAt(_history.Count - 1);
        EmptyHistory.Visibility = Visibility.Collapsed;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(HistoryFilePath)!);
            File.WriteAllText(HistoryFilePath, JsonSerializer.Serialize(_history));
        }
        catch (IOException) { /* Transfer completion must not depend on history storage. */ }
        catch (UnauthorizedAccessException) { }
    }

    private void SendFilesButtonState(bool sending)
    {
        TransferProgress.IsIndeterminate = false;
        TransferStatus.Opacity = sending ? 1 : 0.85;
    }

    private static string FormatBytes(long bytes) =>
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
