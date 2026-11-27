using System;
using Eolent.Kernel.Audit;
using Eolent.Kernel.Domain;
using Eolent.Kernel.Tenants;

namespace RealWorld.Conduit.Domain;

/// <summary>
/// One tag of an article: a row of a join table, one per (article, tag) pair, with the position the tag had in the list that was sent (the list keeps its order). The list of tags of the site is a query of this
/// table. Written by <c>ArticleService</c> only; no native endpoint. Versioned for the same reason as <see cref="Follow"/>: a lost race on its delete is then a <c>ConcurrencyConflictException</c> that
/// <c>ConflictRetry</c> repeats.
/// </summary>
public sealed class ArticleTag : ITenantScoped, IVersioned
{
    /// <summary>The identifier, a UUIDv7 from <c>IIdGenerator</c>.</summary>
    public Guid Id { get; set; }

    /// <summary>The tenant the row belongs to; the data layer stamps it and never lets it change.</summary>
    public Guid TenantId { get; set; }

    /// <summary>The article.</summary>
    public Guid ArticleId { get; set; }

    /// <summary>The tag, as it was sent (trimmed).</summary>
    public string Tag { get; set; } = string.Empty;

    /// <summary>Its place in the article's list, from 0.</summary>
    public int Position { get; set; }

    /// <summary>The concurrency token; the data layer sets it. Not audited.</summary>
    [AuditIgnore]
    public string Version { get; set; } = string.Empty;
}
