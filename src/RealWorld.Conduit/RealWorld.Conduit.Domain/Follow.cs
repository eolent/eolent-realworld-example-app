using System;
using Eolent.Kernel.Audit;
using Eolent.Kernel.Domain;
using Eolent.Kernel.Tenants;

namespace RealWorld.Conduit.Domain;

/// <summary>
/// One account following another: a row of a join table, one per (follower, followee) pair (a unique index). It is made and removed, never changed; it is still versioned, because the data layer turns a lost race on a
/// versioned row (two unfollows of the same pair) into <c>ConcurrencyConflictException</c>, which <c>ConflictRetry</c> repeats, and leaves one on an unversioned row a raw EF exception. There is no native endpoint for it;
/// <c>ProfileService</c> writes it, and whether a caller follows a profile is a query of this table, not a stored counter.
/// </summary>
public sealed class Follow : ITenantScoped, IVersioned
{
    /// <summary>The identifier, a UUIDv7 from <c>IIdGenerator</c>.</summary>
    public Guid Id { get; set; }

    /// <summary>The tenant the row belongs to; the data layer stamps it and never lets it change.</summary>
    public Guid TenantId { get; set; }

    /// <summary>The account that follows.</summary>
    public Guid FollowerId { get; set; }

    /// <summary>The account that is followed.</summary>
    public Guid FolloweeId { get; set; }

    /// <summary>When the follow was made.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>The concurrency token; the data layer sets it. Not audited.</summary>
    [AuditIgnore]
    public string Version { get; set; } = string.Empty;
}
