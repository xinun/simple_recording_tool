using System.Security.Cryptography;
using System.Text.Json;

namespace MeetRecorder;

internal sealed record SignedUpdate(Version Version, long Length, string Sha256, byte[] Envelope)
{
    internal const int MaxEnvelopeSize = 16 * 1024;
    private const long MaxExecutableSize = 512L * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<byte[]> ReadEnvelopeAsync(Stream stream, CancellationToken cancellationToken)
    {
        var bytes = new byte[MaxEnvelopeSize + 1];
        var length = await stream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, cancellationToken)
            .ConfigureAwait(false);
        if (length > MaxEnvelopeSize) throw new InvalidDataException("업데이트 정보가 너무 큽니다.");
        return bytes[..length];
    }

    public static SignedUpdate Verify(byte[] envelope)
    {
        using var resource = typeof(SignedUpdate).Assembly.GetManifestResourceStream("MeetRecorder.UpdateSigningPublicKey.txt")
            ?? throw new InvalidOperationException("업데이트 공개키를 찾을 수 없습니다.");
        using var reader = new StreamReader(resource);
        return Verify(envelope, Convert.FromBase64String(reader.ReadToEnd()));
    }

    internal static SignedUpdate Verify(byte[] envelope, byte[] publicKey)
    {
        if (envelope.Length > MaxEnvelopeSize) throw new InvalidDataException("업데이트 정보가 너무 큽니다.");
        var signed = JsonSerializer.Deserialize<EnvelopeData>(envelope, JsonOptions);
        if (signed is not { Payload: { Length: > 0 } payload, Signature: { Length: 64 } signature })
            throw new InvalidDataException("업데이트 서명 정보가 올바르지 않습니다.");

        using var verifier = ECDsa.Create();
        verifier.ImportSubjectPublicKeyInfo(publicKey, out _);
        if (!verifier.VerifyData(payload, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
            throw new InvalidDataException("업데이트 서명을 확인할 수 없습니다.");

        var manifest = JsonSerializer.Deserialize<ManifestData>(payload, JsonOptions);
        if (manifest is not { App: "MeetRecorder", Runtime: "win-x64", Size: > 0 and <= MaxExecutableSize,
                Version: { } versionText, Sha256: { Length: 64 } hash } ||
            !System.Version.TryParse(versionText, out var version) || version.Build < 0 || version.Revision >= 0 ||
            version.ToString() != versionText || !hash.All(Uri.IsHexDigit))
            throw new InvalidDataException("업데이트 내용이 올바르지 않습니다.");

        return new SignedUpdate(version, manifest.Size, hash, envelope);
    }

    public bool MatchesFile(string path)
    {
        using var file = File.OpenRead(path);
        return file.Length == Length &&
            Convert.ToHexString(SHA256.HashData(file)).Equals(Sha256, StringComparison.OrdinalIgnoreCase);
    }

    private sealed record EnvelopeData(byte[]? Payload, byte[]? Signature);
    private sealed record ManifestData(string? App, string? Runtime, string? Version, long Size, string? Sha256);
}
