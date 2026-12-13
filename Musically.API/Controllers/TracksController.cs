using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Musically.API.Auth;
using Musically.API.Music;
using Musically.API.Persistence.Music.Catalog;

namespace Musically.API.Controllers;

public sealed record CreateTrackRequest(
    string? ProviderType,
    string? ExternalTrackId,
    string? RawTitle,
    string? CleanTitle,
    string? ArtistName,
    string? AlbumArtUrl,
    string? AudioUrl,
    int? StartOffsetMs,
    int? DurationMs,
    bool? IsActive);

public sealed record UpdateTrackRequest(
    string? RawTitle,
    string? CleanTitle,
    string? ArtistName,
    string? AlbumArtUrl,
    string? AudioUrl,
    int? StartOffsetMs,
    int? DurationMs,
    bool? IsActive);

/// <summary>
/// Admin-only track catalog management endpoints (never accessible to non-admin Players or anonymous callers).
/// </summary>
[ApiController]
[Authorize(Policy = AuthConstants.AdminPolicy)]
[Route("api/tracks")]
public sealed class TracksController(ITrackCatalogService trackCatalog) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> ListTracksAsync(
        [FromQuery] string? providerType = null,
        [FromQuery] bool? isActive = null,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<CatalogTrackRecord> tracks = await trackCatalog.ListTracksAsync(
            providerType,
            isActive,
            cancellationToken);
        return Ok(tracks);
    }

    [HttpPost]
    public async Task<IActionResult> CreateTrackAsync(
        [FromBody] CreateTrackRequest request,
        CancellationToken cancellationToken = default)
    {
        CreateTrackInput input = new(
            request.ProviderType,
            request.ExternalTrackId,
            request.RawTitle,
            request.CleanTitle,
            request.ArtistName,
            request.AlbumArtUrl,
            request.AudioUrl,
            request.StartOffsetMs ?? 0,
            request.DurationMs ?? 30000,
            request.IsActive ?? true);

        return await trackCatalog.CreateTrackAsync(input, cancellationToken) switch
        {
            CatalogTrackRecord created => Created($"/api/tracks/{created.TrackId:D}", created),
            TrackValidationError err => BadRequest(new { error = err.ErrorCode, message = err.Message }),
            TrackConflict conflict => Conflict(new { error = "track_conflict", message = conflict.Message })
        };
    }

    [HttpPatch("{trackId:guid}")]
    public async Task<IActionResult> UpdateTrackAsync(
        Guid trackId,
        [FromBody] UpdateTrackRequest request,
        CancellationToken cancellationToken = default)
    {
        UpdateTrackInput input = new(
            request.RawTitle,
            request.CleanTitle,
            request.ArtistName,
            request.AlbumArtUrl,
            request.AudioUrl,
            request.StartOffsetMs,
            request.DurationMs,
            request.IsActive);

        return await trackCatalog.UpdateTrackAsync(trackId, input, cancellationToken) switch
        {
            CatalogTrackRecord updated => Ok(updated),
            TrackValidationError err => BadRequest(new { error = err.ErrorCode, message = err.Message }),
            TrackNotFound => NotFound(new { error = "track_not_found", message = "Track was not found." })
        };
    }

    [HttpDelete("{trackId:guid}")]
    public async Task<IActionResult> DeleteTrackAsync(
        Guid trackId,
        CancellationToken cancellationToken = default) =>
        await trackCatalog.DeleteTrackAsync(trackId, cancellationToken) switch
        {
            DeletedTrackResult deleted => Ok(new { deleted = true, trackId = deleted.TrackId }),
            TrackNotFound => NotFound(new { error = "track_not_found", message = "Track was not found." }),
            TrackConflict conflict => Conflict(new { error = "track_in_use", message = conflict.Message })
        };
}
