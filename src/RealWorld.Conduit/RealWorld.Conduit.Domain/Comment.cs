using System;
using Eolent.Kernel.Audit;
using Eolent.Kernel.Domain;
using Eolent.Kernel.Tenants;

namespace RealWorld.Conduit.Domain;

/// <summary>
/// A comment on an article. It is tenant-scoped and versioned (the native Delete checks <c>If-Match</c>, and a lost race on a delete is a conflict the retry repeats). It is written and deleted, never changed.
/// Besides its UUID it has a <see cref="Number"/>, a whole number the database draws from a sequence: the RealWorld API names comments by number, the native API by id.
/// </summary>
public sealed class Comment : ITenantScoped, IVersioned
{
    /// <summary>The identifier, a UUIDv7 from <c>IIdGenerator</c>.</summary>
    public Guid Id { get; set; }

    /// <summary>The tenant the row belongs to; the data layer stamps it and never lets it change.</summary>
    public Guid TenantId { get; set; }

    /// <summary>The number the RealWorld API shows as <c>id</c>: drawn from a database sequence when the row is inserted (0 until then), unique, never reused.</summary>
    public long Number { get; set; }

    /// <summary>The article it is on (the comment goes with the article).</summary>
    public Guid ArticleId { get; set; }

    /// <summary>The account that wrote it.</summary>
    public Guid AuthorId { get; set; }

    /// <summary>The body.</summary>
    public string Body { get; set; } = string.Empty;

    /// <summary>When the row was created.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>The concurrency token and the version the API shows; the data layer sets it on every change. Not audited: it changes with every change.</summary>
    [AuditIgnore]
    public string Version { get; set; } = string.Empty;

    /// <summary>Bookkeeping that changes with every change: kept out of the change sets of the audit entries.</summary>
    [AuditIgnore]
    public DateTimeOffset UpdatedAt { get; set; }
}
