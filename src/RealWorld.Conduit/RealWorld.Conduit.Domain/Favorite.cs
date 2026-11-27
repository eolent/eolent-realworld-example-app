using System;
using Eolent.Kernel.Audit;
using Eolent.Kernel.Domain;
using Eolent.Kernel.Tenants;

namespace RealWorld.Conduit.Domain;

/// <summary>
/// One account's favorite of one article: a row of a join table, one per (article, account) pair (a unique index). Made and removed, never changed; versioned for the reason given on <see cref="Follow"/>.
/// Whether the caller favorited an article and how many accounts did are queries of this table, not stored counters. No native endpoint; <c>ArticleService</c> writes it.
/// </summary>
public sealed class Favorite : ITenantScoped, IVersioned
{
    /// <summary>The identifier, a UUIDv7 from <c>IIdGenerator</c>.</summary>
    public Guid Id { get; set; }

    /// <summary>The tenant the row belongs to; the data layer stamps it and never lets it change.</summary>
    public Guid TenantId { get; set; }

    /// <summary>The article.</summary>
    public Guid ArticleId { get; set; }

    /// <summary>The account that favorited it.</summary>
    public Guid AccountId { get; set; }

    /// <summary>When it was made.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>The concurrency token; the data layer sets it. Not audited.</summary>
    [AuditIgnore]
    public string Version { get; set; } = string.Empty;
}
