using System.Security.Cryptography;

namespace Wordrum.Core.Persistence;

/// <summary>Content hashes identify files (audio, stems, fonts) independently of their names, and key the analysis cache.</summary>
public static class ContentHash
{
    public static async Task<string> Sha256Async(Stream stream, CancellationToken cancellationToken = default)
    {
        byte[] hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexStringLower(hash);
    }
}
