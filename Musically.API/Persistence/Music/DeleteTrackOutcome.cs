namespace Musically.API.Persistence.Music;

public union DeleteTrackOutcome(DeletedTrackResult, TrackNotFound, TrackConflict);
