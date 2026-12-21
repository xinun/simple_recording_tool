using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace MeetRecorder;

internal static class PortableUpdate
{
    private const string StagePrefix = ".MeetRecorder-update-";
    private const string HelperName = "MeetRecorder.Updater.exe";
    private const string PackageName = "MeetRecorder.next.exe";
    private const string BackupName = "MeetRecorder.previous.exe";
    private const string ManifestName = "latest.json";
    private static readonly HttpClient DownloadClient = new() { Timeout = Timeout.InfiniteTimeSpan };

    [UnconditionalSuppressMessage("SingleFile", "IL3000", Justification = "An empty assembly location identifies the bundled executable.")]
    private static bool IsPortable => typeof(PortableUpdate).Assembly.Location.Length == 0;

    public static async Task DownloadAndPrepareAsync(ReleaseUpdate release, SignedUpdate manifest,
        IProgress<int> progress, CancellationToken cancellationToken)
    {
        if (!IsPortable) throw new InvalidOperationException("포터블 실행 파일에서 앱 내 업데이트를 사용할 수 있습니다.");
        var applicationPath = Environment.ProcessPath ?? throw new InvalidOperationException("실행 파일 경로를 찾지 못했습니다.");
        var token = Guid.NewGuid().ToString("N");
        var stage = Path.Combine(Path.GetDirectoryName(applicationPath)!, StagePrefix + token);
        Directory.CreateDirectory(stage);

        try
        {
            var package = Path.Combine(stage, PackageName);
            await DownloadAsync(release.DownloadUrl, manifest, package, progress, cancellationToken).ConfigureAwait(false);
            await File.WriteAllBytesAsync(Path.Combine(stage, ManifestName), manifest.Envelope, cancellationToken).ConfigureAwait(false);
            var helper = Path.Combine(stage, HelperName);
            File.Copy(applicationPath, helper);
            await StartHelperAsync(helper, token, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            CleanStage(stage, removeBackup: false);
            throw;
        }
    }

    private static async Task DownloadAsync(string url, SignedUpdate manifest, string path,
        IProgress<int> progress, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var token = timeout.Token;
        using var response = await DownloadClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long length && length != manifest.Length)
            throw new InvalidDataException("다운로드 파일 크기가 업데이트 정보와 다릅니다.");

        await using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[65536];
        long received = 0;
        var reported = -1;
        int count;
        while ((count = await source.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
        {
            received += count;
            if (received > manifest.Length) throw new InvalidDataException("다운로드 파일이 예상보다 큽니다.");
            await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            hash.AppendData(buffer, 0, count);
            var percent = (int)(received * 100 / manifest.Length);
            if (percent != reported)
            {
                progress.Report(percent);
                reported = percent;
            }
        }

        if (received != manifest.Length ||
            !Convert.ToHexString(hash.GetHashAndReset()).Equals(manifest.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("다운로드 파일을 검증하지 못했습니다.");
    }

    private static async Task StartHelperAsync(string helper, string token, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, ReadyEventName(token));
        using var process = StartProcess(helper, "--apply-update", Environment.ProcessId.ToString());
        try
        {
            var outcome = await Task.Run(() =>
                WaitHandle.WaitAny([ready, cancellationToken.WaitHandle], TimeSpan.FromSeconds(20))).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (outcome != 0 || process.HasExited)
                throw new IOException("업데이트 도우미를 시작하지 못했습니다.");
        }
        catch
        {
            if (!process.HasExited)
            {
                process.Kill();
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
            throw;
        }
    }

    public static int ApplyWhenClosed(int parentId)
    {
        var helper = Environment.ProcessPath;
        var stage = helper is null ? null : Path.GetDirectoryName(helper);
        var stageName = Path.GetFileName(stage);
        if (!IsPortable || stage is null || stageName is null || Path.GetFileName(helper) != HelperName ||
            !stageName.StartsWith(StagePrefix, StringComparison.Ordinal) ||
            !Guid.TryParseExact(stageName[StagePrefix.Length..], "N", out _) || IsReparsePoint(stage))
            return 1;

        try
        {
            var token = stageName[StagePrefix.Length..];
            using var parent = Process.GetProcessById(parentId);
            var applicationPath = parent.MainModule?.FileName;
            if (applicationPath is null || !string.Equals(Path.GetDirectoryName(applicationPath), Path.GetDirectoryName(stage),
                    StringComparison.OrdinalIgnoreCase))
                return 1;

            var manifest = ReadManifest(stage);
            var package = Path.Combine(stage, PackageName);
            if (manifest.Version <= ReleaseUpdate.CurrentVersion || IsReparsePoint(package) || !manifest.MatchesFile(package))
                return 1;

            using var ready = EventWaitHandle.OpenExisting(ReadyEventName(token));
            ready.Set();
            if (!parent.WaitForExit(30_000)) return 1;

            return ReplaceAndRestart(applicationPath, helper!, stage, token, package, manifest);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Debug.WriteLine(exception);
            return 1;
        }
    }

    private static int ReplaceAndRestart(string applicationPath, string helper, string stage, string token,
        string package, SignedUpdate manifest)
    {
        var backup = Path.Combine(stage, BackupName);
        var mutexId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(applicationPath.ToUpperInvariant())));
        using var updateLock = new Mutex(false, $@"Local\MeetRecorder-Update-File-{mutexId}");
        try
        {
            if (!updateLock.WaitOne(TimeSpan.FromSeconds(20))) return 1;
        }
        catch (AbandonedMutexException) { }

        try
        {
            if (IsReparsePoint(applicationPath) || !HashFile(applicationPath).SequenceEqual(HashFile(helper)))
                throw new IOException("실행 파일이 변경되었습니다.");
            if (IsReparsePoint(package) || !manifest.MatchesFile(package))
                throw new InvalidDataException("업데이트 파일이 변경되었습니다.");

            File.Replace(package, applicationPath, backup);
            using var replacement = StartProcess(applicationPath, "--finish-update", token, Environment.ProcessId.ToString());
            if (replacement.WaitForExit(1200))
                throw new IOException("새 버전이 시작되지 않았습니다.");
            return 0;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Debug.WriteLine(exception);
            try
            {
                if (File.Exists(backup))
                {
                    if (File.Exists(applicationPath)) File.Replace(backup, applicationPath, null);
                    else File.Move(backup, applicationPath);
                }
                using var previous = StartProcess(applicationPath, "--finish-update", token, Environment.ProcessId.ToString());
                MessageBox.Show("업데이트를 완료하지 못했습니다. 알림에서 다시 시도하거나 릴리스 페이지에서 직접 받으세요.",
                    "업데이트 실패", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception recoveryError) when (recoveryError is not OutOfMemoryException)
            {
                Debug.WriteLine(recoveryError);
                MessageBox.Show($"실행 파일을 다시 열지 못했습니다.\n\n실행 파일: {applicationPath}\n백업 위치: {backup}",
                    "업데이트 실패", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            return 1;
        }
        finally
        {
            updateLock.ReleaseMutex();
        }
    }

    public static async Task CleanAfterRestartAsync(string token, int helperId)
    {
        if (!Guid.TryParseExact(token, "N", out _) || Environment.ProcessPath is not { } applicationPath) return;
        var stage = Path.Combine(Path.GetDirectoryName(applicationPath)!, StagePrefix + token);
        try
        {
            if (!Directory.Exists(stage) || IsReparsePoint(stage)) return;
            try
            {
                using var helper = Process.GetProcessById(helperId);
                try
                {
                    if (string.Equals(helper.MainModule?.FileName, Path.Combine(stage, HelperName), StringComparison.OrdinalIgnoreCase))
                    {
                        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                        await helper.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                    }
                }
                catch (InvalidOperationException) when (helper.HasExited) { }
                catch (System.ComponentModel.Win32Exception) when (helper.HasExited) { }
            }
            catch (ArgumentException) { /* The helper already exited. */ }

            var manifest = ReadManifest(stage);
            var currentVersion = ReleaseUpdate.CurrentVersion;
            var removeBackup = manifest.Version.ToString(3) == currentVersion.ToString(3) && manifest.MatchesFile(applicationPath);
            CleanStage(stage, removeBackup);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Debug.WriteLine(exception);
        }
    }

    private static byte[] HashFile(string path)
    {
        using var file = File.OpenRead(path);
        return SHA256.HashData(file);
    }

    private static SignedUpdate ReadManifest(string stage)
    {
        using var file = File.OpenRead(Path.Combine(stage, ManifestName));
        return SignedUpdate.Verify(SignedUpdate.ReadEnvelopeAsync(file, CancellationToken.None).GetAwaiter().GetResult());
    }

    private static Process StartProcess(string path, params string[] arguments)
    {
        var info = new ProcessStartInfo(path) { WorkingDirectory = Path.GetDirectoryName(path)!, UseShellExecute = false };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        return Process.Start(info) ?? throw new IOException("실행 파일을 시작하지 못했습니다.");
    }

    private static string ReadyEventName(string token) => $@"Local\MeetRecorder-Update-Ready-{token}";

    private static bool IsReparsePoint(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private static void CleanStage(string stage, bool removeBackup)
    {
        try
        {
            if (IsReparsePoint(stage)) return;
            foreach (var name in new[] { PackageName, ManifestName, HelperName, BackupName })
            {
                if (name == BackupName && !removeBackup) continue;
                var path = Path.Combine(stage, name);
                if (File.Exists(path) && !IsReparsePoint(path)) File.Delete(path);
            }
            Directory.Delete(stage);
        }
        catch (IOException exception) { Debug.WriteLine(exception); }
        catch (UnauthorizedAccessException exception) { Debug.WriteLine(exception); }
    }
}
