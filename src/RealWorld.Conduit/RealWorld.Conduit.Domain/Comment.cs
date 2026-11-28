using System;
using Eolent.Kernel.Audit;
using Eolent.Kernel.Domain;
using Eolent.Kernel.Tenants;

namespace RealWorld.Conduit.Domain;

/// <summary>The Comment of the Conduit module. It is tenant-scoped, so the data layer isolates its rows by tenant, and versioned, so a change must say which version it is based on.</summary>
public sealed class Comment : ITenantScoped, IVersioned
{
    /// <summary>The identifier, a UUIDv7 from <c>IIdGenerator</c>.</summary>
    public Guid Id { get; set; }

    /// <summary>The tenant the row belongs to; the data layer stamps it and never lets it change.</summary>
    public Guid TenantId { get; set; }

    /// <summary>The number of the comment: the integer id the RealWorld surface shows (the database assigns it from a sequence).</summary>
    public long Number { get; set; }

    /// <summary>The article the comment belongs to.</summary>
    public Guid ArticleId { get; set; }

    /// <summary>The account that wrote the comment: the caller that created it.</summary>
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
