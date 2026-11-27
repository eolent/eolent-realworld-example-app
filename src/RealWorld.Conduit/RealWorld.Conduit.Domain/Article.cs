using System;
using Eolent.Kernel.Audit;
using Eolent.Kernel.Domain;
using Eolent.Kernel.Tenants;

namespace RealWorld.Conduit.Domain;

/// <summary>
/// An article of Conduit. It is tenant-scoped, so the data layer isolates its rows by tenant, and versioned, so a lost race on a change is detected. Its tags are rows of <see cref="ArticleTag"/> (a join table, in the
/// order they were sent); whether it is favorited and how often are queries, never stored counters.
/// </summary>
public sealed class Article : ITenantScoped, IVersioned
{
    /// <summary>The identifier, a UUIDv7 from <c>IIdGenerator</c>.</summary>
    public Guid Id { get; set; }

    /// <summary>The tenant the row belongs to; the data layer stamps it and never lets it change.</summary>
    public Guid TenantId { get; set; }

    /// <summary>The address of the article on the RealWorld surface: the kebab-cased title and a part of the id, unique in the tenant. It is made once and does not change when the title does.</summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>The account that wrote it (the caller of the create; an account of this module).</summary>
    public Guid AuthorId { get; set; }

    /// <summary>The title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>The description.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>The body.</summary>
    public string Body { get; set; } = string.Empty;

    /// <summary>When the row was created.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>The concurrency token and the version the API shows; the data layer sets it on every change. Not audited: it changes with every change.</summary>
    [AuditIgnore]
    public string Version { get; set; } = string.Empty;

    /// <summary>When the article was last changed (its fields or its tags).</summary>
    [AuditIgnore]
    public DateTimeOffset UpdatedAt { get; set; }
}
