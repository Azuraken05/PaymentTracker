using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using PaymentTracker.Core.Services;

namespace PaymentTracker.Server.Services;

public sealed class SignedMediaService
{
    private readonly string _mediaRoot;
    private readonly byte[] _hmacKey;
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp"
    };

    public const long MaxUploadBytes = 10 * 1024 * 1024; // 10 MB

    public SignedMediaService(IOptions<ServerOptions> options)
    {
        var root = options.Value.MediaRootPath;
        _mediaRoot = Path.IsPathRooted(root) ? root : Path.Combine(AppContext.BaseDirectory, root);
        Directory.CreateDirectory(_mediaRoot);
        _hmacKey = SHA256.HashData(Encoding.UTF8.GetBytes("media:" + options.Value.JwtSigningSecret));
    }

    public MediaUploadUrlResult CreateSignedUploadUrl(string baseUrl, string roomId, string fileName)
    {
        var sanitized = SanitizeFileName(fileName);
        var uniqueFileName = $"{Path.GetFileNameWithoutExtension(sanitized)}_{Guid.NewGuid().ToString("N")[..8]}{Path.GetExtension(sanitized)}";
        var expires = DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeSeconds();
        var sig = ComputeSignature(roomId, uniqueFileName, expires);
        var readSig = ComputeReadSignature(roomId, uniqueFileName);
        var cleanBase = baseUrl.TrimEnd('/');
        var uploadUrl = $"{cleanBase}/media/upload/{Uri.EscapeDataString(roomId)}/{Uri.EscapeDataString(uniqueFileName)}?expires={expires}&sig={sig}";
        var publicUrl = $"{cleanBase}/media/files/{Uri.EscapeDataString(roomId)}/{Uri.EscapeDataString(uniqueFileName)}?sig={readSig}";
        return new MediaUploadUrlResult(uploadUrl, publicUrl);
    }

    public bool ValidateSignedUrl(string roomId, string fileName, long expiresUnix, string signatureHex)
    {
        if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() > expiresUnix)
        {
            return false;
        }
        var expected = ComputeSignature(roomId, SanitizeFileName(fileName), expiresUnix);
        return SignatureService.ConstantTimeEquals(expected, signatureHex);
    }

    public bool ValidateReadSignature(string roomId, string fileName, string? signatureHex)
    {
        if (string.IsNullOrWhiteSpace(signatureHex)) return false;
        var expected = ComputeReadSignature(roomId, SanitizeFileName(fileName));
        return SignatureService.ConstantTimeEquals(expected, signatureHex);
    }

    public async Task<string> SaveUploadedFileAsync(string roomId, string fileName, Stream body, CancellationToken ct = default)
    {
        var safeRoom = new string(roomId.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_').ToArray());
        var safeFile = SanitizeFileName(fileName);
        var roomDir = Path.Combine(_mediaRoot, safeRoom);
        Directory.CreateDirectory(roomDir);

        var targetPath = Path.Combine(roomDir, safeFile);
        await using var fs = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None);
        await body.CopyToAsync(fs, ct);
        return targetPath;
    }

    public string? TryResolveFilePath(string roomId, string fileName)
    {
        var safeRoom = new string(roomId.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_').ToArray());
        var safeFile = SanitizeFileName(fileName);
        var path = Path.Combine(_mediaRoot, safeRoom, safeFile);
        return File.Exists(path) ? path : null;
    }

    private static string SanitizeFileName(string fileName)
    {
        var nameOnly = Path.GetFileName(fileName);
        var ext = Path.GetExtension(nameOnly);
        if (string.IsNullOrWhiteSpace(ext) || !AllowedExtensions.Contains(ext))
        {
            ext = ".jpg";
        }
        var stem = Path.GetFileNameWithoutExtension(nameOnly);
        var cleanStem = new string(stem.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_').ToArray());
        if (string.IsNullOrWhiteSpace(cleanStem))
        {
            cleanStem = Guid.NewGuid().ToString("N")[..10];
        }
        return $"{cleanStem}{ext.ToLowerInvariant()}";
    }

    private string ComputeSignature(string roomId, string safeFileName, long expiresUnix)
    {
        var payload = $"{roomId}|{safeFileName}|{expiresUnix}";
        using var hmac = new HMACSHA256(_hmacKey);
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
    }

    private string ComputeReadSignature(string roomId, string safeFileName)
    {
        var payload = $"read|{roomId}|{safeFileName}";
        using var hmac = new HMACSHA256(_hmacKey);
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
    }
}
