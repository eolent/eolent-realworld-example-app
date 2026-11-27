using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Application;

/// <summary>Issues the access token of an account (the host implements it: it owns the signing key). The token names the account (<c>sub</c>) and its tenant (<c>tenant_id</c>).</summary>
public interface IAccessTokenIssuer
{
    /// <summary>A new signed token for <paramref name="account"/>.</summary>
    string Issue(Account account);
}
