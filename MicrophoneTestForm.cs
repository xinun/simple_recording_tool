using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace MeetRecorder;

internal sealed class MicrophoneTestForm : Form
{
    private readonly MMDevice _device;
    private readonly InputMeter _meter = new() { Dock = DockStyle.Fill, Height = 16 };
    private readonly Label _status = new() { Text = "마이크 연결 중…", AutoSize = true, MaximumSize = new Size(365, 0) };
    private readonly System.Windows.Forms.Timer _meterTimer = new() { Interval = 40 };
    private readonly object _peakLock = new();
    private WasapiCapture? _capture;
    private int _peak;
    private double _level;

    public MicrophoneTestForm(MMDevice device)
    {
        _device = device;
        Text = "마이크 확인";
        ClientSize = new Size(415, 176);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;

        var deviceName = device.FriendlyName;
        var deviceLabel = new Label
        {
            Text = deviceName, AutoEllipsis = true, Dock = DockStyle.Fill, Height = 24,
            AccessibleName = deviceName, Margin = new Padding(3, 0, 3, 6),
        };
        var closeButton = new Button
        {
            Text = "닫기", AutoSize = true, Anchor = AnchorStyles.Right,
            DialogResult = DialogResult.Cancel, MinimumSize = new Size(75, 30),
        };
        CancelButton = closeButton;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), ColumnCount = 1, RowCount = 5 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _status.Margin = new Padding(3, 8, 3, 0);
        layout.Controls.Add(deviceLabel, 0, 0);
        layout.Controls.Add(_meter, 0, 1);
        layout.Controls.Add(_status, 0, 2);
        layout.Controls.Add(closeButton, 0, 4);
        Controls.Add(layout);

        _meterTimer.Tick += (_, _) => UpdateMeter();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try
        {
            _capture = new WasapiCapture(_device, true, 40);
            var mixFormat = _capture.WaveFormat;
            // WASAPI shared mode converts the device's mix format to signed 16-bit PCM.
            _capture.WaveFormat = new WaveFormat(mixFormat.SampleRate, 16, mixFormat.Channels);
            _capture.DataAvailable += MeasureInput;
            _capture.RecordingStopped += CaptureStopped;
            _capture.StartRecording();
            _meterTimer.Start();
            _status.Text = "마이크에 대고 말해 보세요.";
        }
        catch (Exception exception)
        {
            ShowCaptureError(exception);
        }
    }

    private void MeasureInput(object? sender, WaveInEventArgs e)
    {
        var peak = 0;
        foreach (var sample in MemoryMarshal.Cast<byte, short>(e.Buffer.AsSpan(0, e.BytesRecorded)))
            peak = Math.Max(peak, Math.Abs((int)sample));

        lock (_peakLock)
            _peak = Math.Max(peak, _peak);
    }

    private void UpdateMeter()
    {
        int peak;
        lock (_peakLock)
        {
            peak = _peak;
            _peak = 0;
        }

        const double FloorDecibels = -50;
        var decibels = 20 * Math.Log10(Math.Max(1, peak) / 32768.0);
        var input = Math.Clamp(1 - decibels / FloorDecibels, 0, 1);
        _level = Math.Max(input, _level - 0.09);
        _meter.SetLevel(_level);
        _status.Text = _level > 0 ? "마이크 입력이 감지됩니다." : "마이크에 대고 말해 보세요.";
    }

    private void CaptureStopped(object? sender, StoppedEventArgs e)
    {
        if (ReferenceEquals(sender, _capture)) ShowCaptureError(e.Exception);
    }

    private void ShowCaptureError(Exception? exception)
    {
        if (exception is not null) System.Diagnostics.Debug.WriteLine(exception);
        StopCapture();
        _meterTimer.Stop();
        _meter.SetLevel(0);
        _status.Text = "마이크 입력을 읽지 못했습니다. 장치 연결과 Windows 마이크 접근 권한을 확인해 주세요.";
    }

    private void StopCapture()
    {
        if (_capture is not { } capture) return;

        _capture = null;
        capture.DataAvailable -= MeasureInput;
        capture.RecordingStopped -= CaptureStopped;
        capture.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _meterTimer.Dispose();
            StopCapture();
        }
        base.Dispose(disposing);
    }

    private sealed class InputMeter : Control
    {
        private double _level;

        public InputMeter()
        {
            DoubleBuffered = true;
            AccessibleName = "마이크 입력 레벨";
            AccessibleRole = AccessibleRole.Indicator;
            BackColor = Color.FromArgb(226, 230, 235);
            ForeColor = Color.FromArgb(24, 122, 77);
        }

        public void SetLevel(double level)
        {
            if (_level == level) return;
            _level = level;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using var brush = new SolidBrush(ForeColor);
            e.Graphics.FillRectangle(brush, 0, 0, (int)Math.Ceiling(Width * _level), Height);
        }
    }
}
