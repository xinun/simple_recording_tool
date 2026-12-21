using System.Diagnostics;
using System.Text.RegularExpressions;
using NAudio.CoreAudioApi;

namespace MeetRecorder;

internal sealed class MainForm : Form
{
    private readonly ComboBox _speakerBox = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox _microphoneBox = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _titleBox = new() { PlaceholderText = "예: ERP 일일회의" };
    private readonly TextBox _folderBox = new() { ReadOnly = true };
    private readonly Button _browseButton = new() { Text = "찾아보기" };
    private readonly Button _refreshButton = new() { Text = "장치 새로고침" };
    private readonly Button _micTestButton = new() { Text = "마이크 확인", Enabled = false };
    private readonly Button _recordButton = new() { Text = "녹음 시작" };
    private readonly Button _openFolderButton = new() { Text = "저장 폴더 열기" };
    private readonly LinkLabel _updateLink = new() { AutoSize = true, Visible = false };
    private readonly Label _statusLabel = new() { Text = "녹음 준비", AutoSize = true };
    private readonly Label _timerLabel = new() { Text = "00:00:00", AutoSize = true };
    private readonly ProgressBar _progressBar = new() { Visible = false, Minimum = 0, Maximum = 100 };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 250 };
    private readonly System.Windows.Forms.Timer _updateTimer = new() { Interval = (int)TimeSpan.FromHours(6).TotalMilliseconds };
    private readonly CancellationTokenSource _updateCancellation = new();
    private readonly AudioRecorder _recorder = new();
    private ReleaseUpdate? _availableUpdate;
    private MMDeviceEnumerator? _deviceEnumerator;
    private DateTime _recordingStartedAt;
    private bool _busy;

    public MainForm()
    {
        Text = $"Windows 음성 녹음기 v{ReleaseUpdate.CurrentVersion.ToString(3)}";
        ClientSize = new Size(540, 475);
        MinimumSize = new Size(500, 500);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Malgun Gothic", 9F);
        BackColor = Color.FromArgb(246, 247, 249);

        BuildLayout();
        _folderBox.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Windows 녹음");
        _titleBox.Text = $"{DateTime.Today:yyyy-MM-dd} 회의록";
        _recordButton.Click += RecordButtonClick;
        _browseButton.Click += BrowseButtonClick;
        _openFolderButton.Click += (_, _) => OpenSaveFolder();
        _refreshButton.Click += (_, _) => LoadDevices();
        _microphoneBox.SelectedIndexChanged += (_, _) => UpdateMicTestAvailability();
        _micTestButton.Click += (_, _) => TestMicrophone();
        _updateLink.LinkClicked += async (_, _) => await ShowUpdateAsync();
        _timer.Tick += (_, _) => UpdateElapsedTime();
        _updateTimer.Tick += async (_, _) => await CheckForUpdateAsync();
        FormClosing += MainFormClosing;
        Shown += async (_, _) =>
        {
            LoadDevices();
            _updateTimer.Start();
            await CheckForUpdateAsync();
        };
    }

    private void BuildLayout()
    {
        var title = new Label
        {
            Text = "Windows 음성 녹음기",
            Font = new Font(Font.FontFamily, 18F, FontStyle.Bold),
            AutoSize = true,
        };
        var description = new Label
        {
            Text = "컴퓨터에서 들리는 회의 소리와 내 마이크를 하나의 MP3로 저장합니다.",
            ForeColor = Color.FromArgb(90, 98, 108),
            AutoSize = true,
        };

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(24),
            ColumnCount = 1,
            RowCount = 10,
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var header = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _updateLink.Anchor = AnchorStyles.Right;
        header.Controls.Add(title, 0, 0);
        header.Controls.Add(_updateLink, 1, 0);
        content.Controls.Add(header);
        content.Controls.Add(description);
        content.Controls.Add(CreateField("녹음 파일 제목", _titleBox));
        content.Controls.Add(CreateFieldWithButton("소리가 나오는 스피커·헤드폰\r\n(화면 녹음이 안 된다면 장비를 확인하고 새로고침을 눌러주세요)",
            _speakerBox, _refreshButton, 40));
        content.Controls.Add(CreateFieldWithButton("마이크", _microphoneBox, _micTestButton, 24));
        content.Controls.Add(CreateFieldWithButton("저장 폴더", _folderBox, _browseButton, 24));
        content.Controls.Add(CreateStatusPanel());
        content.Controls.Add(_progressBar);
        content.Controls.Add(CreateActionPanel());
        Controls.Add(content);
    }

    private static Control CreateFieldWithButton(string label, Control input, Button button, int buttonTop)
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        panel.Controls.Add(CreateField(label, input), 0, 0);
        button.Margin = new Padding(8, buttonTop, 0, 0);
        button.AutoSize = true;
        panel.Controls.Add(button, 1, 0);
        return panel;
    }

    private static Control CreateField(string label, Control input)
    {
        input.Dock = DockStyle.Top;
        input.Height = 30;
        var panel = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, RowCount = 2 };
        panel.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(0, 5, 0, 4) });
        panel.Controls.Add(input);
        return panel;
    }

    private Control CreateStatusPanel()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.White, Margin = new Padding(0, 12, 0, 8) };
        _statusLabel.Location = new Point(14, 19);
        _timerLabel.Font = new Font("Consolas", 17F, FontStyle.Bold);
        _timerLabel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _timerLabel.Location = new Point(390, 13);
        panel.Resize += (_, _) => _timerLabel.Left = panel.ClientSize.Width - _timerLabel.Width - 14;
        panel.Controls.Add(_statusLabel);
        panel.Controls.Add(_timerLabel);
        return panel;
    }

    private Control CreateActionPanel()
    {
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
        };
        _recordButton.AutoSize = true;
        _recordButton.MinimumSize = new Size(115, 38);
        _recordButton.BackColor = Color.FromArgb(20, 24, 31);
        _recordButton.ForeColor = Color.White;
        _recordButton.FlatStyle = FlatStyle.Flat;
        _openFolderButton.AutoSize = true;
        _openFolderButton.MinimumSize = new Size(105, 38);
        panel.Controls.Add(_recordButton);
        panel.Controls.Add(_openFolderButton);
        return panel;
    }

    private void LoadDevices()
    {
        if (_recorder.IsRecording || _busy) return;

        try
        {
            _deviceEnumerator?.Dispose();
            _deviceEnumerator = new MMDeviceEnumerator();
            var speakers = _deviceEnumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
                .Select(device => new DeviceItem(device)).ToArray();
            var microphones = _deviceEnumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active)
                .Select(device => new DeviceItem(device)).ToArray();

            _speakerBox.Items.Clear();
            _microphoneBox.Items.Clear();
            _speakerBox.Items.AddRange(speakers);
            _microphoneBox.Items.Add("사용 안 함 (컴퓨터 소리만 녹음)");
            _microphoneBox.Items.AddRange(microphones);
            SelectDefault(_speakerBox, TryGetDefaultDeviceId(_deviceEnumerator, DataFlow.Render, Role.Multimedia, Role.Console));
            SelectDefault(_microphoneBox, TryGetDefaultDeviceId(_deviceEnumerator, DataFlow.Capture, Role.Communications, Role.Multimedia, Role.Console));
            _statusLabel.Text = speakers.Length > 0 ? "녹음 준비" : "사용 가능한 출력 장치를 확인하세요.";
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, $"오디오 장치를 불러오지 못했습니다.\n\n{exception.Message}", "장치 오류", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static string? TryGetDefaultDeviceId(MMDeviceEnumerator enumerator, DataFlow flow, params Role[] roles)
    {
        foreach (var role in roles)
        {
            try
            {
                using var device = enumerator.GetDefaultAudioEndpoint(flow, role);
                return device.ID;
            }
            catch
            {
                // 일부 PC에는 기본 통신 장치가 지정되어 있지 않을 수 있다.
            }
        }
        return null;
    }

    private static void SelectDefault(ComboBox box, string? deviceId)
    {
        if (deviceId is not null)
        {
            for (var index = 0; index < box.Items.Count; index++)
            {
                if (box.Items[index] is DeviceItem item && item.Device.ID == deviceId)
                {
                    box.SelectedIndex = index;
                    return;
                }
            }
        }
        if (box.Items.Count > 0) box.SelectedIndex = 0;
    }

    private void UpdateMicTestAvailability() =>
        _micTestButton.Enabled = _microphoneBox.Enabled && _microphoneBox.SelectedItem is DeviceItem;

    private void TestMicrophone()
    {
        if (_microphoneBox.SelectedItem is not DeviceItem microphone || _recorder.IsRecording || _busy) return;

        using var dialog = new MicrophoneTestForm(microphone.Device) { Font = Font, BackColor = BackColor };
        dialog.ShowDialog(this);
    }

    private async Task CheckForUpdateAsync()
    {
        var cancellationToken = _updateCancellation.Token;
        try
        {
            var update = await ReleaseUpdate.CheckAsync(cancellationToken);
            if (cancellationToken.IsCancellationRequested) return;

            _availableUpdate = update;
            _updateLink.Text = update is null ? "" : $"새 버전 v{update.Version}";
            _updateLink.Visible = update is not null;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or System.Text.Json.JsonException or OperationCanceledException)
        {
            Debug.WriteLine($"Update check skipped: {exception.Message}");
        }
    }

    private async Task ShowUpdateAsync()
    {
        if (_availableUpdate is not { } update) return;
        if (_recorder.IsRecording || _busy)
        {
            MessageBox.Show(this, "녹음과 MP3 저장을 마친 뒤 업데이트할 수 있습니다.", "앱 업데이트",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var cancellationToken = _updateCancellation.Token;
        _updateLink.Enabled = false;
        try
        {
            var manifest = await update.GetSignedManifestAsync(cancellationToken);
            if (cancellationToken.IsCancellationRequested) return;

            var releaseButton = new TaskDialogButton("릴리스 페이지 보기");
            var updateButton = new TaskDialogButton("업데이트 후 다시 시작");
            var canInstall = manifest is not null && !_recorder.IsRecording && !_busy;
            var page = new TaskDialogPage
            {
                Caption = "앱 업데이트",
                Heading = $"새 버전 v{update.Version}",
                Text = canInstall
                    ? $"승인하면 업데이트 파일({manifest!.Length / (1024.0 * 1024):0.#} MiB)을 내려받아 검증한 뒤 앱을 다시 시작합니다."
                    : "릴리스 페이지에서 새 실행 파일을 내려받을 수 있습니다.",
                Icon = TaskDialogIcon.Information,
            };
            if (canInstall) page.Buttons.Add(updateButton);
            page.Buttons.Add(releaseButton);
            page.Buttons.Add(TaskDialogButton.Cancel);
            var result = TaskDialog.ShowDialog(this, page);
            if (result == releaseButton) OpenUpdateRelease(update);
            if (result != updateButton || manifest is null) return;

            using var progress = new UpdateProgressForm(
                (reporter, token) => PortableUpdate.DownloadAndPrepareAsync(update, manifest, reporter, token))
            {
                Font = Font,
                BackColor = BackColor,
            };
            progress.ShowDialog(this);
            if (progress.Prepared) Close();
            else if (progress.Error is { } error) ShowUpdateError(update, error);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidDataException or
            System.Text.Json.JsonException or System.Security.Cryptography.CryptographicException or OperationCanceledException)
        {
            if (!cancellationToken.IsCancellationRequested) ShowUpdateError(update, exception);
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested) _updateLink.Enabled = true;
        }
    }

    private void ShowUpdateError(ReleaseUpdate update, Exception exception)
    {
        Debug.WriteLine(exception);
        var result = MessageBox.Show(this, $"업데이트 파일을 준비하지 못했습니다.\n\n{exception.Message}\n\n릴리스 페이지를 열까요?",
            "업데이트 오류", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (result == DialogResult.Yes) OpenUpdateRelease(update);
    }

    private void OpenUpdateRelease(ReleaseUpdate update)
    {
        try
        {
            Process.Start(new ProcessStartInfo(update.ReleaseUrl) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            MessageBox.Show(this, $"릴리스 페이지를 열지 못했습니다.\n\n{exception.Message}",
                "업데이트 확인", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async void RecordButtonClick(object? sender, EventArgs e)
    {
        if (_busy) return;
        if (_recorder.IsRecording)
            await StopRecordingAsync();
        else
            StartRecording();
    }

    private void StartRecording()
    {
        if (_speakerBox.SelectedItem is not DeviceItem speaker)
        {
            MessageBox.Show(this, "회의 소리가 나오는 스피커 또는 헤드폰을 선택해주세요.", "장치 선택", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var microphone = _microphoneBox.SelectedItem as DeviceItem;

        try
        {
            Directory.CreateDirectory(_folderBox.Text);
            _recorder.Start(speaker.Device, microphone?.Device, _folderBox.Text);
            _recordingStartedAt = DateTime.Now;
            _timer.Start();
            SetInputsEnabled(false);
            _statusLabel.Text = "● 녹음 중";
            _statusLabel.ForeColor = Color.FromArgb(190, 30, 45);
            _recordButton.Text = "녹음 종료";
            _recordButton.BackColor = Color.FromArgb(190, 30, 45);
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, $"녹음을 시작하지 못했습니다.\n\n{exception.Message}", "녹음 오류", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task StopRecordingAsync()
    {
        _busy = true;
        _timer.Stop();
        _recordButton.Enabled = false;
        _statusLabel.Text = "MP3 저장 중…";
        _statusLabel.ForeColor = Color.FromArgb(45, 55, 70);
        _progressBar.Visible = true;
        _progressBar.Value = 0;

        var progress = new Progress<int>(value => _progressBar.Value = Math.Clamp(value, 0, 100));
        try
        {
            var outputPath = BuildOutputPath();
            await _recorder.StopAndSaveAsync(outputPath, progress);
            var warning = _recorder.CaptureWarning;
            _statusLabel.Text = warning is null ? "저장 완료" : "저장 완료 (장치 오류 발생)";
            MessageBox.Show(this, $"MP3 파일을 저장했습니다.\n\n{outputPath}" +
                (warning is null ? "" : $"\n\n{warning}"), "저장 완료", MessageBoxButtons.OK,
                warning is null ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            OpenSaveFolder();
        }
        catch (Exception exception)
        {
            _statusLabel.Text = "저장 실패";
            MessageBox.Show(this, $"MP3 저장 중 오류가 발생했습니다.\n\n{exception.Message}", "저장 오류", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _busy = false;
            _progressBar.Visible = false;
            _recordButton.Enabled = true;
            _recordButton.Text = "녹음 시작";
            _recordButton.BackColor = Color.FromArgb(20, 24, 31);
            _timerLabel.Text = "00:00:00";
            SetInputsEnabled(true);
        }
    }

    private string BuildOutputPath()
    {
        var title = string.IsNullOrWhiteSpace(_titleBox.Text) ? "회의" : _titleBox.Text.Trim();
        title = Regex.Replace(title, $"[{Regex.Escape(new string(Path.GetInvalidFileNameChars()))}]", "_");
        var defaultTitle = $"{_recordingStartedAt:yyyy-MM-dd} 회의록";
        var baseName = title == defaultTitle
            ? $"{_recordingStartedAt:yyyy-MM-dd_HHmm}_회의록"
            : $"{_recordingStartedAt:yyyy-MM-dd_HHmm}_{title}";
        var path = Path.Combine(_folderBox.Text, baseName + ".mp3");
        var suffix = 2;
        while (File.Exists(path)) path = Path.Combine(_folderBox.Text, $"{baseName}_{suffix++}.mp3");
        return path;
    }

    private void BrowseButtonClick(object? sender, EventArgs e)
    {
        using var dialog = new FolderBrowserDialog { SelectedPath = _folderBox.Text, ShowNewFolderButton = true };
        if (dialog.ShowDialog(this) == DialogResult.OK) _folderBox.Text = dialog.SelectedPath;
    }

    private void OpenSaveFolder()
    {
        Directory.CreateDirectory(_folderBox.Text);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_folderBox.Text}\"") { UseShellExecute = true });
    }

    private void UpdateElapsedTime()
    {
        var elapsed = DateTime.Now - _recordingStartedAt;
        _timerLabel.Text = $"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
    }

    private void SetInputsEnabled(bool enabled)
    {
        _speakerBox.Enabled = enabled;
        _microphoneBox.Enabled = enabled;
        _titleBox.Enabled = enabled;
        _browseButton.Enabled = enabled;
        _refreshButton.Enabled = enabled;
        UpdateMicTestAvailability();
    }

    private async void MainFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_recorder.IsRecording && !_busy)
        {
            _deviceEnumerator?.Dispose();
            _recorder.Dispose();
            return;
        }

        e.Cancel = true;
        if (_busy) return;
        var result = MessageBox.Show(this, "녹음 중입니다. 저장하지 않고 종료할까요?", "종료 확인", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (result != DialogResult.Yes) return;
        _busy = true;
        await _recorder.CancelAsync();
        _recorder.Dispose();
        _deviceEnumerator?.Dispose();
        FormClosing -= MainFormClosing;
        Close();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            _timer.Dispose();
            _updateTimer.Dispose();
            _updateCancellation.Cancel();
            _updateCancellation.Dispose();
            _recorder.Dispose();
            _deviceEnumerator?.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed record DeviceItem(MMDevice Device)
    {
        public override string ToString() => Device.FriendlyName;
    }
}
