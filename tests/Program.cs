using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using MeetRecorder;
using NAudio.Wave;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

var currentVersion = new Version(0, 1, 2, 0);
var release = JsonSerializer.Deserialize<ReleaseUpdate.Release>("""
    {
        "tag_name": "v0.1.10",
        "draft": false,
        "prerelease": false,
        "assets": [{ "name": "MeetRecorder.exe", "state": "uploaded", "size": 1024 }]
    }
    """, new JsonSerializerOptions(JsonSerializerDefaults.Web))
    ?? throw new InvalidOperationException("Expected release metadata.");
var availableUpdate = ReleaseUpdate.GetAvailableUpdate(release, currentVersion);
Check(availableUpdate?.ReleaseUrl == "https://github.com/xinun/simple_recording_tool/releases/tag/v0.1.10",
    "A newer published release with an executable must link to its GitHub release.");
Check(ReleaseUpdate.GetAvailableUpdate(release with { Tag = "v0.1.2" }, currentVersion) is null &&
    ReleaseUpdate.GetAvailableUpdate(release with { Tag = "v0.1.1" }, currentVersion) is null,
    "Equal and older versions must stay hidden.");
Check(ReleaseUpdate.GetAvailableUpdate(release with { Tag = "v0.1.10-preview.1" }, currentVersion) is null &&
    ReleaseUpdate.GetAvailableUpdate(release with { Draft = true }, currentVersion) is null &&
    ReleaseUpdate.GetAvailableUpdate(release with { Prerelease = true }, currentVersion) is null,
    "The portable app only offers published stable versions.");
Check(ReleaseUpdate.GetAvailableUpdate(release with { Assets = [] }, currentVersion) is null &&
    ReleaseUpdate.GetAvailableUpdate(release with { Assets = [new("MeetRecorder.exe", "starter", 0)] }, currentVersion) is null,
    "An update is available only when its executable is uploaded.");

Check(availableUpdate is { HasManifest: false } &&
    ReleaseUpdate.GetAvailableUpdate(release with
    {
        Assets = [new("MeetRecorder.exe", "uploaded", 1024), new("latest.json", "uploaded", 300)],
    }, currentVersion) is { HasManifest: true },
    "A release without a signed manifest must retain the manual link.");

using var signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
var packageBytes = new byte[] { 1, 2, 3, 4 };
var signedPayload = JsonSerializer.SerializeToUtf8Bytes(new
{
    app = "MeetRecorder", runtime = "win-x64", version = "0.2.0", size = packageBytes.Length,
    sha256 = Convert.ToHexString(SHA256.HashData(packageBytes)),
});
var signature = signingKey.SignData(signedPayload, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
var envelope = JsonSerializer.SerializeToUtf8Bytes(new { payload = signedPayload, signature });
var update = SignedUpdate.Verify(envelope, signingKey.ExportSubjectPublicKeyInfo());
Check(update.Version == new Version(0, 2, 0), "A correctly signed manifest must identify its approved version.");
var changedPayload = (byte[])signedPayload.Clone();
changedPayload[0] ^= 1;
var tampered = JsonSerializer.SerializeToUtf8Bytes(new { payload = changedPayload, signature });
try
{
    SignedUpdate.Verify(tampered, signingKey.ExportSubjectPublicKeyInfo());
    throw new Exception("Expected a signature mismatch.");
}
catch (InvalidDataException) { }

var deviceError = new IOException("Device disconnected");
var early = new FakeCapture();
using (var tracker = new CaptureStopTracker(early))
{
    early.End(deviceError);
    Check(await tracker.StopAsync().WaitAsync(TimeSpan.FromSeconds(2)) == deviceError,
        "An earlier device failure must complete the stop and preserve its warning.");
    Check(early.StopCalls == 0, "An already stopped device must not be stopped again.");
}
Check(early.Subscribers == 0, "The event subscription must be released.");

var normal = new FakeCapture();
using (var tracker = new CaptureStopTracker(normal))
{
    Check(await tracker.StopAsync().WaitAsync(TimeSpan.FromSeconds(2)) is null,
        "Normal stop must succeed, including a synchronous event.");
}

var pending = new FakeCapture { StopImmediately = false };
using (var tracker = new CaptureStopTracker(pending))
{
    var stop = tracker.StopAsync();
    Check(!stop.IsCompleted, "Saving must wait for the final audio callback.");
    pending.End(deviceError);
    Check(await stop.WaitAsync(TimeSpan.FromSeconds(2)) == deviceError,
        "Device failure during stop must not discard the recording.");
}

var directory = Path.Combine(Path.GetTempPath(), "RecorderChecks-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
try
{
    var packagePath = Path.Combine(directory, "package.exe");
    File.WriteAllBytes(packagePath, packageBytes);
    Check(update.MatchesFile(packagePath), "The signed executable digest must match before replacement.");
    packageBytes[0] ^= 1;
    File.WriteAllBytes(packagePath, packageBytes);
    Check(!update.MatchesFile(packagePath), "A same-size modified executable must be rejected.");

    var wav = Path.Combine(directory, "input.wav");
    using (var writer = new WaveFileWriter(wav, new WaveFormat(44100, 16, 2)))
        writer.Write(new byte[176400], 0, 176400);

    using var recorder = new AudioRecorder();
    typeof(AudioRecorder).GetField("_speakerTempPath", BindingFlags.NonPublic | BindingFlags.Instance)!
        .SetValue(recorder, wav);
    var disconnected = new FakeCapture();
    var stopped = new CaptureStopTracker(disconnected);
    disconnected.End(deviceError);
    typeof(AudioRecorder).GetField("_speakerStop", BindingFlags.NonPublic | BindingFlags.Instance)!
        .SetValue(recorder, stopped);
    typeof(AudioRecorder).GetProperty("IsRecording")!.SetValue(recorder, true);
    var output = Path.Combine(directory, "saved.mp3");
    await recorder.StopAndSaveAsync(output).WaitAsync(TimeSpan.FromSeconds(10));
    Check(recorder.CaptureWarning is not null, "A recovered recording must report device interruption.");
    Check(!File.Exists(wav), "Temporary WAV should be removed after successful save.");
    Check(File.Exists(output) && new FileInfo(output).Length > 0, "MP3 must be finalized and moved.");
    Check(!File.Exists(output + ".partial"), "No partial file should remain after success.");
    using var reader = new Mp3FileReader(output);
    Check(reader.TotalTime.TotalSeconds > 0, "The saved MP3 must be readable.");

    using (var writer = new WaveFileWriter(wav, new WaveFormat(44100, 16, 2)))
        writer.Write(new byte[176400], 0, 176400);
    typeof(AudioRecorder).GetField("_speakerTempPath", BindingFlags.NonPublic | BindingFlags.Instance)!
        .SetValue(recorder, wav);
    typeof(AudioRecorder).GetProperty("IsRecording")!.SetValue(recorder, true);
    var invalidFolder = Path.Combine(directory, "not-a-directory");
    File.WriteAllText(invalidFolder, "block directory creation");
    try
    {
        await recorder.StopAndSaveAsync(Path.Combine(invalidFolder, "failed.mp3"));
        throw new Exception("Expected a save error.");
    }
    catch (IOException exception)
    {
        Check(File.Exists(wav) && exception.Message.Contains(wav), "Save failure must preserve and identify the WAV.");
    }
}
finally
{
    Directory.Delete(directory, true);
}
Console.WriteLine("PASS: release selection, signed manifest and executable integrity, capture stop, recovered MP3/readback, WAV preservation.");

sealed class FakeCapture : IWaveIn
{
    private EventHandler<StoppedEventArgs>? _stopped;
    public int Subscribers { get; private set; }
    public int StopCalls { get; private set; }
    public bool StopImmediately { get; init; } = true;
    public WaveFormat WaveFormat { get; set; } = new(44100, 16, 2);
    public event EventHandler<WaveInEventArgs>? DataAvailable { add { } remove { } }
    public event EventHandler<StoppedEventArgs>? RecordingStopped
    {
        add { _stopped += value; Subscribers++; }
        remove { _stopped -= value; Subscribers--; }
    }
    public void StartRecording() { }
    public void StopRecording()
    {
        StopCalls++;
        if (StopImmediately) End(null);
    }
    public void End(Exception? error) => _stopped?.Invoke(this, new StoppedEventArgs(error));
    public void Dispose() { }
}
