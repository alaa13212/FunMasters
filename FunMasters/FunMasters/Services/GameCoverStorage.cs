using FunMasters.Extensions;

namespace FunMasters.Services;

using System.Net.Http;

/// <summary>A cover on disk, opened for sending.</summary>
public sealed record GameCoverFile(Stream Content, string ContentType, string FileName);

public class GameCoverStorage(IWebHostEnvironment env, HttpClient http)
{
    private static readonly Dictionary<Guid, DateTime> Cache = new();

    // Telegram's ceiling for a photo, and the size above which a cover is not worth sending.
    private const long MaxCoverBytes = 10 * 1024 * 1024;

    private string GetFilePath(Guid gameId)
        => Path.Combine(env.WebRootPath, "uploads", "gamecovers", gameId.ToString("n"));

    public string GetPublicUrl(Guid gameId)
        => $"/uploads/gamecovers/{gameId:n}?{GetFileTimestamp(gameId)}";

    private string GetFileTimestamp(Guid gameId)
    {
        return Cache.GetOrSet(gameId, key => File.GetLastWriteTimeUtc(GetFilePath(key))).Ticks.ToString();
    }

    public async Task<string> SaveCoverAsync(string sourceUrl, Guid gameId)
    {
        // ensure directory exists
        var dir = Path.Combine(env.WebRootPath, "uploads", "gamecovers");
        Directory.CreateDirectory(dir);
        
        var filePath = GetFilePath(gameId);

        if (!sourceUrl.Contains("https:"))
            sourceUrl = "https:" + sourceUrl;
        using var response = await http.GetAsync(sourceUrl);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync();
        await using var fileStream = File.Create(filePath);
        await stream.CopyToAsync(fileStream);

        Cache[gameId] = DateTime.UtcNow;

        return GetPublicUrl(gameId);
    }

    /// <summary>
    /// Opens a game's cover for sending as a photo. Null when there is no cover, or when it is not
    /// a type Telegram accepts as a photo.
    /// </summary>
    public GameCoverFile? OpenCover(Guid gameId)
    {
        var filePath = GetFilePath(gameId);
        if (!File.Exists(filePath))
            return null;

        var length = new FileInfo(filePath).Length;
        if (length == 0 || length > MaxCoverBytes)
            return null;

        var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var kind = DetectImageKind(stream);
        if (kind == null)
        {
            stream.Dispose();
            return null;
        }

        return new GameCoverFile(stream, kind.Value.ContentType, kind.Value.FileName);
    }

    /// <summary>
    /// The image type, read from the file's first bytes: covers are stored without an extension,
    /// so the name on disk says nothing about what they hold.
    /// </summary>
    private static (string ContentType, string FileName)? DetectImageKind(Stream stream)
    {
        Span<byte> head = stackalloc byte[4];
        if (stream.Read(head) < 4)
            return null;
        stream.Position = 0;

        if (head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF)
            return ("image/jpeg", "cover.jpg");
        if (head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47)
            return ("image/png", "cover.png");

        return null;
    }
}