namespace CamCare.Infrastructure.Persistence;

internal sealed class AuditRow
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid? ActorId { get; set; }
    public string Action { get; set; } = null!;
    public string EntityType { get; set; } = null!;
    public Guid? EntityId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
