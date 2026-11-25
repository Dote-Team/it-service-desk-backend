using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using ServiceDesk.Application.Common;

namespace ServiceDesk.Infrastructure.Storage;

public class FileStorageOptions
{
    public const string Section = "Storage";

    /// <summary>Folder for attachments. Relative paths are resolved against the app's content root.
    /// Must be outside wwwroot so files are only reachable through the authorized download endpoints.</summary>
    public string RootPath { get; set; } = "App_Data/attachments";
}

/// <summary>Stores files on local disk under yyyy/MM/{guid}{ext}. Keys are generated server-side only.</summary>
public partial class LocalFileStorage : IFileStorage
{
    private readonly string _root;

    public LocalFileStorage(IOptions<FileStorageOptions> options, IHostEnvironment env)
    {
        _root = Path.GetFullPath(Path.IsPathRooted(options.Value.RootPath)
            ? options.Value.RootPath
            : Path.Combine(env.ContentRootPath, options.Value.RootPath));
        Directory.CreateDirectory(_root);
    }

    public async Task<string> SaveAsync(Stream content, string extension, CancellationToken ct)
    {
        if (!ExtensionPattern().IsMatch(extension)) throw new ArgumentException("Invalid extension.", nameof(extension));

        var now = DateTime.UtcNow;
        var key = $"{now:yyyy}/{now:MM}/{Guid.NewGuid():N}{extension}";
        var path = PathFor(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await content.CopyToAsync(file, ct);
        return key;
    }

    public Stream OpenRead(string key) =>
        new FileStream(PathFor(key), FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);

    public void Delete(string key)
    {
        var path = PathFor(key);
        if (File.Exists(path)) File.Delete(path);
    }

    private string PathFor(string key)
    {
        if (!KeyPattern().IsMatch(key)) throw new ArgumentException("Invalid storage key.", nameof(key));
        return Path.Combine(_root, key.Replace('/', Path.DirectorySeparatorChar));
    }

    [GeneratedRegex(@"^\d{4}/\d{2}/[0-9a-f]{32}\.[a-z0-9]{1,8}$")]
    private static partial Regex KeyPattern();

    [GeneratedRegex(@"^\.[a-z0-9]{1,8}$")]
    private static partial Regex ExtensionPattern();
}
