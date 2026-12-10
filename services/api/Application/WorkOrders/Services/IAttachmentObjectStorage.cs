namespace MaintenX.Api.Application.WorkOrders.Services;

using System.Security.Cryptography;

public interface IAttachmentObjectStorage
{
    Task PutObjectAsync(string storageKey, Stream content, CancellationToken ct = default);
    Task<(Stream Content, long SizeBytes, string Sha256Hex)?> OpenReadAsync(string storageKey, CancellationToken ct = default);
    Task<bool> DeleteObjectAsync(string storageKey, CancellationToken ct = default);
}

public sealed class LocalPrivateAttachmentObjectStorage : IAttachmentObjectStorage
{
    private readonly string _rootDirectory;

    public LocalPrivateAttachmentObjectStorage(IConfiguration configuration)
    {
        var configured = configuration["Storage:LocalPrivateRoot"];
        _rootDirectory = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(Path.GetTempPath(), "maintenx-private-attachments")
            : configured;
        Directory.CreateDirectory(_rootDirectory);
    }

    public async Task PutObjectAsync(string storageKey, Stream content, CancellationToken ct = default)
    {
        var fullPath = ResolveSafePath(storageKey);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        await using var fs = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await content.CopyToAsync(fs, ct);
    }

    public async Task<(Stream Content, long SizeBytes, string Sha256Hex)?> OpenReadAsync(string storageKey, CancellationToken ct = default)
    {
        var fullPath = ResolveSafePath(storageKey);
        if (!File.Exists(fullPath)) return null;

        long size;
        string hashHex;
        await using (var hashStream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
        {
            size = hashStream.Length;
            var hash = await SHA256.HashDataAsync(hashStream, ct);
            hashHex = Convert.ToHexString(hash);
        }

        Stream readStream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        return (readStream, size, hashHex);
    }

    public Task<bool> DeleteObjectAsync(string storageKey, CancellationToken ct = default)
    {
        var fullPath = ResolveSafePath(storageKey);
        if (!File.Exists(fullPath)) return Task.FromResult(false);
        File.Delete(fullPath);
        return Task.FromResult(true);
    }

    private string ResolveSafePath(string storageKey)
    {
        if (string.IsNullOrWhiteSpace(storageKey) || storageKey.Contains("..", StringComparison.Ordinal))
            throw new InvalidOperationException("Invalid attachment storage key.");

        var normalized = storageKey.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
        var combined = Path.GetFullPath(Path.Combine(_rootDirectory, normalized));
        var rootFull = Path.GetFullPath(_rootDirectory);
        if (!combined.StartsWith(rootFull, StringComparison.Ordinal))
            throw new InvalidOperationException("Attachment path escapes private storage root.");
        return combined;
    }
}
