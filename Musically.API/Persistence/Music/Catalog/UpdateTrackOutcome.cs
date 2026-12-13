using Musically.API.Music;

namespace Musically.API.Persistence.Music.Catalog;

public union UpdateTrackOutcome(CatalogTrackRecord, TrackValidationError, TrackNotFound);
