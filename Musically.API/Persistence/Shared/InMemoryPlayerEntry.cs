namespace Musically.API.Persistence.Shared;

internal sealed class InMemoryPlayerEntry
{
    public Guid PublicPlayerId { get; } = Guid.NewGuid();
    public required string DisplayName { get; set; }
    public Guid? UserId { get; set; }
    public int TotalScore { get; set; }
}
