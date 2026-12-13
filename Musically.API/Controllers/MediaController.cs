using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Musically.API.Music.Local;

namespace Musically.API.Controllers;

/// <summary>
/// Streams whitelisted bundled demo MP3 tracks with HTTP Range (<c>206 Partial Content</c>) support.
/// </summary>
[ApiController]
[AllowAnonymous]
public sealed class MediaController(IHostEnvironment environment) : ControllerBase
{
    [HttpGet("/media/{trackId:guid}")]
    public IActionResult GetMedia(Guid trackId)
    {
        if (!LocalDemoTrackCatalog.TryGetMediaFileName(trackId, out string fileName))
        {
            return NotFound(new
            {
                error = "media_not_found",
                message = "Requested media track was not found."
            });
        }

        string? resolvedPath = ResolveMediaFilePath(fileName);
        if (resolvedPath is null)
        {
            return NotFound(new
            {
                error = "media_file_missing",
                message = "Bundled media asset is not available on disk."
            });
        }

        return PhysicalFile(resolvedPath, "audio/mpeg", enableRangeProcessing: true);
    }

    private string? ResolveMediaFilePath(string fileName)
    {
        string contentRootMedia = Path.GetFullPath(Path.Combine(environment.ContentRootPath, "Media", fileName));
        if (System.IO.File.Exists(contentRootMedia))
        {
            return contentRootMedia;
        }

        string baseDirMedia = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "Media", fileName));
        return System.IO.File.Exists(baseDirMedia) ? baseDirMedia : null;
    }
}
