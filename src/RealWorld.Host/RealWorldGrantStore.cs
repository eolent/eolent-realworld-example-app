using System;
using System.Collections.Frozen;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Authorization;
using RealWorld.Conduit.Application;

namespace RealWorld.Host;

/// <summary>
/// The grants of the application: those of <see cref="ConduitGrantStore"/> (every account the member set, a moderator also the moderator set) and, for a moderator, the read of the tenant's audit log
/// (<see cref="AuditLogsRead"/>), the one permission of another module that RealWorld hands out. The module does not know the audit module, so the host adds it.
/// </summary>
public sealed class RealWorldGrantStore : IGrantStore
{
    /// <summary>The permission of the audit module's read API (<c>/api/v1/audit-logs</c>).</summary>
    public const string AuditLogsRead = "Audit.AuditLogs.Read";

    private readonly ConduitGrantStore _conduit;

    /// <summary>Creates the store; it lives as long as the request.</summary>
    public RealWorldGrantStore(ConduitGrantStore conduit)
    {
        ArgumentNullException.ThrowIfNull(conduit);
        _conduit = conduit;
    }

    /// <inheritdoc />
    public async Task<Grants> GetGrantsAsync(Guid principalId, Guid? tenantId, CancellationToken cancellationToken)
    {
        var grants = await _conduit.GetGrantsAsync(principalId, tenantId, cancellationToken).ConfigureAwait(false);
        return grants.Permissions.Contains(ConduitPermissions.ArticlesModerate)
            ? new Grants(grants.IsTenantAdministrator, grants.Permissions.Append(AuditLogsRead).ToFrozenSet(StringComparer.Ordinal))
            : grants;
    }
}
