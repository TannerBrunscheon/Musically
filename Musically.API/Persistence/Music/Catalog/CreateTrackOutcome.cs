using Musically.API.Music;

namespace Musically.API.Persistence.Music.Catalog;

public union CreateTrackOutcome(CatalogTrackRecord, TrackValidationError, TrackConflict);
