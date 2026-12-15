namespace CamCare.Domain.Common;

/// <summary>Base class for every domain object that has an identity.</summary>
public abstract class Entity
{
    // Version 7 ids are time-ordered, which keeps database indexes compact.
    public Guid Id { get; protected set; } = Guid.CreateVersion7();
}
