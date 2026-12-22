using Musically.API.Game;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using Musically.API.Contracts;
using Musically.API.Music;
using Musically.API.Music.Local;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Persistence.Shared;

/// <summary>
/// Single shared in-memory state store backing all in-memory persistence roles and <see cref="InMemoryTrackCatalogService"/>
/// when PostgreSQL is not configured.
/// </summary>
public sealed class InMemoryRoomDatabase
{
    internal ConcurrentDictionary<string, InMemoryRoomEntry> Rooms { get; } = new(StringComparer.Ordinal);
    internal ConcurrentDictionary<string, List<PersistedRoomEventRecord>> RoomEvents { get; } = new(StringComparer.Ordinal);
    internal ConcurrentDictionary<string, PersistedRoomSnapshotRecord> RoomSnapshots { get; } = new(StringComparer.Ordinal);
    private readonly Lock _tracksLock = new();
    private readonly List<CatalogTrackRecord> _tracks;

    public InMemoryRoomDatabase(IEnumerable<SelectedTrack>? seedTracks = null)
    {
        _tracks = seedTracks is null
            ? [.. LocalDemoTrackCatalog.Tracks]
            : seedTracks.Select(ToCatalogRecord).ToList();
    }

    public void RegisterRoom(
        string roomCode,
        Guid hostUserId,
        string hostTokenHash,
        int totalRounds,
        string ownerInstanceId,
        string providerType = "local",
        string? externalPlaylistId = null,
        IReadOnlyList<SelectedTrack>? playlistTracks = null,
        int songsPerRound = 1,
        ScoringMode scoringMode = ScoringMode.Absolute,
        IReadOnlyList<RoomRoundPlanSpec>? roundPlans = null)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        string normalizedProvider = string.IsNullOrWhiteSpace(providerType)
            ? "local"
            : providerType.Trim().ToLowerInvariant();
        InMemoryRoomEntry entry = new()
        {
            RoomCode = normalizedCode,
            HostUserId = hostUserId,
            HostTokenHash = hostTokenHash,
            TotalRounds = totalRounds,
            OwnerInstanceId = ownerInstanceId,
            ProviderType = normalizedProvider,
            ExternalPlaylistId = string.IsNullOrWhiteSpace(externalPlaylistId) ? null : externalPlaylistId.Trim(),
            PlaylistTracks = playlistTracks is { Count: > 0 } ? [.. playlistTracks] : null,
            SongsPerRound = Math.Max(1, songsPerRound),
            ScoringMode = scoringMode
        };

        if (roundPlans is { Count: > 0 })
        {
            foreach (RoomRoundPlanSpec plan in roundPlans)
            {
                entry.RoundPlans[plan.GameRoundNumber] = plan;
            }
        }

        Rooms[normalizedCode] = entry;
    }

    public void UpdateHostTokenHash(string roomCode, string hostTokenHash)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        if (Rooms.TryGetValue(normalizedCode, out InMemoryRoomEntry? room))
        {
            lock (room)
            {
                room.HostTokenHash = hostTokenHash;
            }
        }
    }

    public void SetTracks(IEnumerable<SelectedTrack> tracks)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        lock (_tracksLock)
        {
            _tracks.Clear();
            _tracks.AddRange(tracks.Select(ToCatalogRecord));
        }
    }

    internal IReadOnlyList<CatalogTrackRecord> GetCatalogSnapshot(string? providerType, bool? isActive)
    {
        string? normalizedProvider = string.IsNullOrWhiteSpace(providerType)
            ? null
            : providerType.Trim().ToLowerInvariant();

        lock (_tracksLock)
        {
            return _tracks
                .Where(t =>
                    (normalizedProvider is null || string.Equals(t.ProviderType, normalizedProvider, StringComparison.OrdinalIgnoreCase)) &&
                    (!isActive.HasValue || t.IsActive == isActive.Value))
                .OrderBy(t => t.CreatedAtUtc)
                .ThenBy(t => t.TrackId)
                .ToArray();
        }
    }

    internal CatalogTrackRecord? GetCatalogTrack(Guid trackId)
    {
        lock (_tracksLock)
        {
            return _tracks.FirstOrDefault(t => t.TrackId == trackId);
        }
    }

    internal IReadOnlyList<SelectedTrack> GetSelectedTracksByIds(IReadOnlyCollection<Guid> trackIds)
    {
        if (trackIds is null || trackIds.Count == 0)
        {
            return [];
        }

        HashSet<Guid> wanted = [.. trackIds];
        lock (_tracksLock)
        {
            return _tracks
                .Where(t => wanted.Contains(t.TrackId))
                .Select(ToSelectedTrack)
                .ToArray();
        }
    }

    internal bool TryAddCatalogTrack(CatalogTrackRecord track)
    {
        lock (_tracksLock)
        {
            if (!string.IsNullOrWhiteSpace(track.ExternalTrackId) &&
                _tracks.Any(t =>
                    string.Equals(t.ProviderType, track.ProviderType, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(t.ExternalTrackId, track.ExternalTrackId, StringComparison.Ordinal)))
            {
                return false;
            }

            if (_tracks.Any(t => t.TrackId == track.TrackId))
            {
                return false;
            }

            _tracks.Add(track);
            return true;
        }
    }

    internal CatalogTrackRecord? UpdateCatalogTrack(Guid trackId, Func<CatalogTrackRecord, CatalogTrackRecord> updater)
    {
        lock (_tracksLock)
        {
            int index = _tracks.FindIndex(t => t.TrackId == trackId);
            if (index < 0)
            {
                return null;
            }

            CatalogTrackRecord updated = updater(_tracks[index]);
            _tracks[index] = updated;
            return updated;
        }
    }

    internal bool RemoveCatalogTrack(Guid trackId)
    {
        lock (_tracksLock)
        {
            int index = _tracks.FindIndex(t => t.TrackId == trackId);
            if (index < 0)
            {
                return false;
            }

            _tracks.RemoveAt(index);
            return true;
        }
    }

    internal bool IsTrackReferencedByAnyRoom(Guid trackId)
    {
        foreach (InMemoryRoomEntry room in Rooms.Values)
        {
            lock (room)
            {
                if (room.UsedTrackIds.Contains(trackId))
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal CatalogTrackRecord UpsertExternalCatalogTrack(
        string providerType,
        string externalTrackId,
        string rawTitle,
        string cleanTitle,
        string artistName,
        string? albumArtUrl,
        int startOffsetMs,
        int durationMs,
        int? releaseYear = null)
    {
        lock (_tracksLock)
        {
            int index = _tracks.FindIndex(t =>
                string.Equals(t.ProviderType, providerType, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(t.ExternalTrackId, externalTrackId, StringComparison.Ordinal));

            if (index >= 0)
            {
                CatalogTrackRecord existing = _tracks[index];
                CatalogTrackRecord updated = existing with
                {
                    RawTitle = rawTitle,
                    CleanTitle = cleanTitle,
                    ArtistName = artistName,
                    AlbumArtUrl = albumArtUrl,
                    AudioUrl = null,
                    StartOffsetMs = startOffsetMs,
                    DurationMs = durationMs,
                    IsActive = true,
                    ReleaseYear = releaseYear ?? existing.ReleaseYear
                };
                _tracks[index] = updated;
                return updated;
            }

            CatalogTrackRecord created = new(
                Guid.NewGuid(),
                providerType,
                externalTrackId,
                rawTitle,
                cleanTitle,
                artistName,
                albumArtUrl,
                null,
                startOffsetMs,
                durationMs,
                true,
                DateTimeOffset.UtcNow,
                releaseYear);
            _tracks.Add(created);
            return created;
        }
    }

    internal void SeedMissingLocalDemoTracks(IReadOnlyList<CatalogTrackRecord> demoTracks)
    {
        lock (_tracksLock)
        {
            foreach (CatalogTrackRecord demo in demoTracks)
            {
                int existingIdx = _tracks.FindIndex(t =>
                    t.TrackId == demo.TrackId ||
                    (!string.IsNullOrWhiteSpace(demo.ExternalTrackId) &&
                     string.Equals(t.ProviderType, demo.ProviderType, StringComparison.OrdinalIgnoreCase) &&
                     string.Equals(t.ExternalTrackId, demo.ExternalTrackId, StringComparison.Ordinal)));

                if (existingIdx < 0)
                {
                    _tracks.Add(demo);
                }
                else if (_tracks[existingIdx].TrackId == demo.TrackId &&
                         (_tracks[existingIdx].StartOffsetMs != demo.StartOffsetMs ||
                          _tracks[existingIdx].DurationMs != demo.DurationMs))
                {
                    _tracks[existingIdx] = _tracks[existingIdx] with
                    {
                        StartOffsetMs = demo.StartOffsetMs,
                        DurationMs = demo.DurationMs
                    };
                }
            }
        }
    }

    internal SelectedTrack SelectTrackCore(
        InMemoryRoomEntry? room,
        string? providerTypeOverride,
        IReadOnlyCollection<Guid>? allowedTrackIds,
        Guid? preferredTrackId = null)
    {
        if (preferredTrackId.HasValue)
        {
            if (room?.PlaylistTracks is { Count: > 0 } roomPlaylist)
            {
                SelectedTrack? playlistMatch = roomPlaylist.FirstOrDefault(t => t.TrackId == preferredTrackId.Value);
                if (playlistMatch is not null)
                {
                    return playlistMatch;
                }
            }

            lock (_tracksLock)
            {
                CatalogTrackRecord? catalogMatch = _tracks.FirstOrDefault(t => t.IsActive && t.TrackId == preferredTrackId.Value);
                if (catalogMatch is not null)
                {
                    return ToSelectedTrack(catalogMatch);
                }
            }
        }

        string effectiveProvider = !string.IsNullOrWhiteSpace(providerTypeOverride)
            ? providerTypeOverride.Trim().ToLowerInvariant()
            : (!string.IsNullOrWhiteSpace(room?.ProviderType) ? room.ProviderType.Trim().ToLowerInvariant() : "local");

        HashSet<Guid>? allowedSet = allowedTrackIds is { Count: > 0 }
            ? [.. allowedTrackIds]
            : null;

        if (room?.PlaylistTracks is { Count: > 0 } playlistTracks)
        {
            List<SelectedTrack> matchingPlaylist = playlistTracks
                .Where(t =>
                    string.Equals(t.ProviderType, effectiveProvider, StringComparison.OrdinalIgnoreCase) &&
                    (allowedSet is null || allowedSet.Contains(t.TrackId)))
                .ToList();
            if (matchingPlaylist.Count > 0)
            {
                List<SelectedTrack> unusedPlaylist = matchingPlaylist
                    .Where(t => !room.UsedTrackIds.Contains(t.TrackId))
                    .ToList();
                return unusedPlaylist.Count > 0
                    ? unusedPlaylist[RandomNumberGenerator.GetInt32(unusedPlaylist.Count)]
                    : matchingPlaylist[RandomNumberGenerator.GetInt32(matchingPlaylist.Count)];
            }
        }

        List<SelectedTrack> snapshot;
        lock (_tracksLock)
        {
            snapshot = _tracks
                .Where(t =>
                    t.IsActive &&
                    string.Equals(t.ProviderType, effectiveProvider, StringComparison.OrdinalIgnoreCase) &&
                    (allowedSet is null || allowedSet.Contains(t.TrackId)))
                .Select(ToSelectedTrack)
                .ToList();
        }

        if (snapshot.Count == 0)
        {
            throw new InvalidOperationException($"No active tracks are available for provider '{effectiveProvider}'.");
        }

        if (room is not null)
        {
            List<SelectedTrack> unused = snapshot.Where(t => !room.UsedTrackIds.Contains(t.TrackId)).ToList();
            if (unused.Count > 0)
            {
                return unused[RandomNumberGenerator.GetInt32(unused.Count)];
            }
        }

        return snapshot[RandomNumberGenerator.GetInt32(snapshot.Count)];
    }

    internal void SetRoomStatus(string roomCode, RoomStatus status)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        if (Rooms.TryGetValue(normalizedCode, out InMemoryRoomEntry? room))
        {
            lock (room)
            {
                room.Status = status;
                room.HeartbeatUtc = DateTimeOffset.UtcNow;
            }
        }
    }

    private static SelectedTrack ToSelectedTrack(CatalogTrackRecord track) =>
        new(
            track.TrackId,
            track.RawTitle,
            track.CleanTitle,
            track.ArtistName,
            track.AlbumArtUrl,
            track.ProviderType,
            !string.IsNullOrWhiteSpace(track.AudioUrl) ? track.AudioUrl : track.ExternalTrackId ?? string.Empty,
            track.StartOffsetMs,
            track.DurationMs,
            track.ReleaseYear);

    private static CatalogTrackRecord ToCatalogRecord(SelectedTrack track) =>
        new(
            track.TrackId,
            string.IsNullOrWhiteSpace(track.ProviderType) ? "local" : track.ProviderType.Trim().ToLowerInvariant(),
            string.Equals(track.ProviderType, "local", StringComparison.OrdinalIgnoreCase) ? null : track.PlaybackUri,
            track.RawTitle,
            track.CleanTitle,
            track.ArtistName,
            track.AlbumArtUrl,
            string.Equals(track.ProviderType, "local", StringComparison.OrdinalIgnoreCase) ? track.PlaybackUri : null,
            Math.Max(0, track.StartOffsetMs),
            Math.Max(1, track.DurationMs),
            true,
            DateTimeOffset.UtcNow,
            track.ReleaseYear);
}
