using System;
using Eolent.Kernel.Audit;
using Eolent.Kernel.Domain;
using Eolent.Kernel.Tenants;

namespace RealWorld.Conduit.Domain;

/// <summary>The Account of the Conduit module. It is tenant-scoped, so the data layer isolates its rows by tenant, and versioned, so a change must say which version it is based on.</summary>
public sealed class Account : ITenantScoped, IVersioned
{
    /// <summary>The identifier, a UUIDv7 from <c>IIdGenerator</c>.</summary>
    public Guid Id { get; set; }

    /// <summary>The tenant the row belongs to; the data layer stamps it and never lets it change.</summary>
    public Guid TenantId { get; set; }

    /// <summary>The username.</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>The email.</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>The bio.</summary>
    public string? Bio { get; set; }

    /// <summary>The image.</summary>
    public string? Image { get; set; }

    /// <summary>The PBKDF2 hash of the password (algorithm, iterations, salt and hash in one string). Sensitive: listed in the manifest's <c>sensitiveProperties</c>, redacted by the audit log, never in a response, an event or a log line.</summary>
    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>Whether the account holds the moderator set of permissions. False on registration; changed only by the native action <c>set-moderator</c> and the startup bootstrap; in no request or response record.</summary>
    public bool IsModerator { get; set; }

    /// <summary>When the row was created.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>The concurrency token and the version the API shows; the data layer sets it on every change. Not audited: it changes with every change.</summary>
    [AuditIgnore]
    public string Version { get; set; } = string.Empty;

    /// <summary>Bookkeeping that changes with every change: kept out of the change sets of the audit entries.</summary>
    [AuditIgnore]
    public DateTimeOffset UpdatedAt { get; set; }
}
