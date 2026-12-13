namespace Musically.API.Persistence.Music.Catalog;

public union DeleteTrackOutcome(DeletedTrackResult, TrackNotFound, TrackConflict);
