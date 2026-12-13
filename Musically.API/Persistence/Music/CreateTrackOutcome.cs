using Musically.API.Music;

namespace Musically.API.Persistence.Music;

public union CreateTrackOutcome(CatalogTrackRecord, TrackValidationError, TrackConflict);
