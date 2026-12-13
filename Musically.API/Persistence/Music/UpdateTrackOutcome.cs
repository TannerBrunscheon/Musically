using Musically.API.Music;

namespace Musically.API.Persistence.Music;

public union UpdateTrackOutcome(CatalogTrackRecord, TrackValidationError, TrackNotFound);
