namespace MeetRecorder;

internal sealed class UpdateProgressForm : Form
{
    private readonly ProgressBar _bar = new() { Dock = DockStyle.Top, Height = 16 };
    private readonly Label _status = new() { Text = "업데이트 파일 내려받는 중…", AutoSize = true };
    private readonly Button _cancelButton = new() { Text = "취소", AutoSize = true, Anchor = AnchorStyles.Right };
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Func<IProgress<int>, CancellationToken, Task> _prepare;
    private bool _finished;

    public UpdateProgressForm(Func<IProgress<int>, CancellationToken, Task> prepare)
    {
        _prepare = prepare;
        Text = "앱 업데이트";
        ClientSize = new Size(380, 132);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = false;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 1 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.Controls.Add(_status);
        layout.Controls.Add(_bar);
        layout.Controls.Add(_cancelButton);
        Controls.Add(layout);
        _cancelButton.Click += (_, _) => CancelPreparation();
        CancelButton = _cancelButton;
    }

    public bool Prepared { get; private set; }
    public Exception? Error { get; private set; }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        var progress = new Progress<int>(value =>
        {
            if (_finished || _cancellation.IsCancellationRequested) return;
            _bar.Value = value;
            _status.Text = value == 100 ? "업데이트 파일 확인 중…" : $"업데이트 파일 내려받는 중… {value}%";
        });
        try
        {
            await _prepare(progress, _cancellation.Token);
            Prepared = true;
        }
        catch (OperationCanceledException) when (_cancellation.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OutOfMemoryException) { Error = exception; }
        finally
        {
            _finished = true;
            Close();
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_finished)
        {
            e.Cancel = true;
            CancelPreparation();
        }
        base.OnFormClosing(e);
    }

    private void CancelPreparation()
    {
        _cancellation.Cancel();
        _cancelButton.Enabled = false;
        _status.Text = "업데이트 취소 중…";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed) _cancellation.Dispose();
        base.Dispose(disposing);
    }
}
