using System;
using System.Collections.Frozen;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Authorization;

namespace RealWorld.Conduit.Application;

/// <summary>
/// The application's <see cref="IGrantStore"/> (the identity module is not installed): a principal is an <c>Account</c> of the tenant. Every account holds the member set, an account with the moderator flag also the
/// moderator set; an id that names no account, and every host-level request, holds nothing. Nobody is a tenant administrator.
/// </summary>
public sealed class ConduitGrantStore : IGrantStore
{
    private static readonly Grants None = new(false, FrozenSet<string>.Empty);
    private readonly IAccountStore _store;

    /// <summary>Creates the store; it lives as long as the request.</summary>
    public ConduitGrantStore(IAccountStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <inheritdoc />
    public async Task<Grants> GetGrantsAsync(Guid principalId, Guid? tenantId, CancellationToken cancellationToken)
    {
        if (tenantId is null)
        {
            return None;
        }

        var moderator = await _store.IsModeratorAsync(principalId, cancellationToken).ConfigureAwait(false);
        return moderator is null ? None : new Grants(false, ConduitPermissions.For(moderator.Value));
    }
}
