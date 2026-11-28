using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Authorization;
using Eolent.Kernel.Errors;
using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Application;

/// <summary>The permissions of the module (module.json declares them) and the two sets the grant store hands out.</summary>
public static class ConduitPermissions
{
    /// <summary>Read articles.</summary>
    public const string ArticlesRead = "Conduit.Articles.Read";

    /// <summary>Create articles.</summary>
    public const string ArticlesCreate = "Conduit.Articles.Create";

    /// <summary>Change one's own articles.</summary>
    public const string ArticlesUpdate = "Conduit.Articles.Update";

    /// <summary>Delete one's own articles.</summary>
    public const string ArticlesDelete = "Conduit.Articles.Delete";

    /// <summary>With <see cref="ArticlesDelete"/>: delete another's article through the native operation.</summary>
    public const string ArticlesModerate = "Conduit.Articles.Moderate";

    /// <summary>Read comments.</summary>
    public const string CommentsRead = "Conduit.Comments.Read";

    /// <summary>Create comments.</summary>
    public const string CommentsCreate = "Conduit.Comments.Create";

    /// <summary>Delete one's own comments.</summary>
    public const string CommentsDelete = "Conduit.Comments.Delete";

    /// <summary>With <see cref="CommentsDelete"/>: delete another's comment through the native operation.</summary>
    public const string CommentsModerate = "Conduit.Comments.Moderate";

    /// <summary>Read accounts with their e-mail address (an audited read).</summary>
    public const string AccountsRead = "Conduit.Accounts.Read";

    /// <summary>Change accounts.</summary>
    public const string AccountsUpdate = "Conduit.Accounts.Update";

    /// <summary>Promote or demote a moderator.</summary>
    public const string AccountsSetModerator = "Conduit.Accounts.SetModerator";

    /// <summary>Read the audit log (a permission of the audit module; the moderator reads it).</summary>
    public const string AuditRead = "Audit.AuditLogs.Read";

    /// <summary>What every account holds.</summary>
    public static readonly IReadOnlySet<string> Member = new HashSet<string>(StringComparer.Ordinal)
    {
        ArticlesRead, ArticlesCreate, ArticlesUpdate, ArticlesDelete, CommentsRead, CommentsCreate, CommentsDelete,
    };

    /// <summary>What an account with the moderator flag holds: the member set and the moderator rows.</summary>
    public static readonly IReadOnlySet<string> Moderator = new HashSet<string>(Member, StringComparer.Ordinal)
    {
        ArticlesModerate, CommentsModerate, AccountsRead, AccountsUpdate, AccountsSetModerator, AuditRead,
    };
}

/// <summary>The error codes of the module (module.json lists them with their status).</summary>
public static class ConduitErrors
{
    /// <summary>409: a username or an e-mail address that another account has.</summary>
    public const string TakenCode = "Conduit.Accounts.Taken";

    /// <summary>401: an e-mail address and password that match no account.</summary>
    public const string InvalidCredentialsCode = "Conduit.Accounts.InvalidCredentials";

    /// <summary>409: the demotion of the last moderator.</summary>
    public const string LastModeratorCode = "Conduit.Accounts.LastModerator";

    /// <summary>The value of <paramref name="field"/> belongs to another account.</summary>
    public static EolentException Taken(string field) => EolentException.Of(TakenCode, 409, ("field", field));

    /// <summary>The credentials match no account.</summary>
    public static EolentException InvalidCredentials() => EolentException.Of(InvalidCredentialsCode, 401);

    /// <summary>The last moderator cannot be demoted.</summary>
    public static EolentException LastModerator() => EolentException.Of(LastModeratorCode, 409);

    /// <summary>A validation error with one item.</summary>
    public static EolentValidationException Invalid(string field) => new([ValidationItem.Invalid("/" + field)]);

    /// <summary>A validation error for a missing value.</summary>
    public static EolentValidationException Required(string field) => new([ValidationItem.Required("/" + field)]);
}

/// <summary>Tells the use cases what a failure of the database means, without the use cases knowing the database (the Infrastructure layer implements it).</summary>
public interface IDataErrors
{
    /// <summary>True when the failure is a lost race that a new attempt may win: an optimistic concurrency conflict, a serialization failure or a deadlock.</summary>
    bool IsConflict(Exception exception);

    /// <summary>True when the failure is a unique constraint that another row already satisfies.</summary>
    bool IsDuplicate(Exception exception);
}

/// <summary>
/// Runs a use case again, in a new scope (a new unit of work), when it lost a race against a concurrent change: a client of the RealWorld surface sends no version, so a lost race must not fail.
/// The Infrastructure layer implements it with the kernel's <c>ConflictRetry</c>; after the last attempt it throws <c>EolentUnavailableException</c> (503 with Retry-After).
/// </summary>
public interface IConflictRetry
{
    /// <summary>Runs <paramref name="work"/> with the services of a fresh scope until it does not lose a race.</summary>
    Task<T> RunAsync<T>(Func<IServiceProvider, CancellationToken, Task<T>> work, CancellationToken cancellationToken);
}

/// <summary>Who is calling: the account of the caller, from the kernel's caller.</summary>
public sealed class CurrentAccount
{
    private readonly ICallerAccessor _callers;

    /// <summary>Creates the accessor.</summary>
    public CurrentAccount(ICallerAccessor callers)
    {
        ArgumentNullException.ThrowIfNull(callers);
        _callers = callers;
    }

    /// <summary>The kernel's caller, or null for an anonymous request.</summary>
    public Caller? Caller => _callers.Current;

    /// <summary>The account id of the caller, or null for an anonymous request.</summary>
    public Guid? Id => _callers.Current?.Id;

    /// <summary>The account id of the caller; 401 when nobody is signed in.</summary>
    public Guid RequireId() => _callers.Current?.Id ?? throw EolentException.Unauthenticated();
}

/// <summary>PBKDF2 password hashes from the .NET runtime (no package): <c>pbkdf2-sha512$iterations$salt$hash</c>.</summary>
public static class PasswordHasher
{
    /// <summary>The iterations of a new hash (OWASP's figure for PBKDF2-HMAC-SHA512).</summary>
    public const int Iterations = 210_000;

    private const int SaltBytes = 16;
    private const int HashBytes = 32;
    private const string Scheme = "pbkdf2-sha512";

    /// <summary>The hash of a password, with a new random salt.</summary>
    public static string Hash(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA512, HashBytes);
        return string.Join('$', Scheme, Iterations.ToString(CultureInfo.InvariantCulture), Convert.ToBase64String(salt), Convert.ToBase64String(hash));
    }

    /// <summary>Whether the password matches the hash (in constant time).</summary>
    public static bool Verify(string password, string stored)
    {
        ArgumentNullException.ThrowIfNull(password);
        var parts = (stored ?? string.Empty).Split('$');
        if (parts.Length != 4 || parts[0] != Scheme || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var iterations) || iterations < 1)
        {
            return false;
        }

        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA512, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

/// <summary>The rules of the values that both surfaces check the same way.</summary>
public static partial class ConduitRules
{
    /// <summary>The shortest password (NIST 800-63B).</summary>
    public const int PasswordMinLength = 8;

    /// <summary>The longest password.</summary>
    public const int PasswordMaxLength = 256;

    /// <summary>The longest tag.</summary>
    public const int TagLength = 100;

    /// <summary>The most tags of an article.</summary>
    public const int MaxTags = 50;

    /// <summary>The longest slug.</summary>
    public const int SlugLength = 360;

    /// <summary>Whether the text looks like an e-mail address (one @, something before it, a dot after it, no spaces).</summary>
    public static bool IsEmail(string text) => text is not null && EmailPattern().IsMatch(text);

    /// <summary>The address in the form it is stored and compared in.</summary>
    public static string NormalizeEmail(string email) => (email ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>The slug of a title: lower case letters and digits joined by hyphens.</summary>
    public static string Slugify(string title)
    {
        var builder = new StringBuilder();
        foreach (var c in (title ?? string.Empty).Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsAsciiLetterOrDigit(c))
            {
                builder.Append(char.ToLowerInvariant(c));
            }
            else if (builder.Length > 0 && builder[^1] != '-')
            {
                builder.Append('-');
            }
        }

        var slug = builder.ToString().Trim('-');
        if (slug.Length > 300)
        {
            slug = slug[..300].Trim('-');
        }

        return slug.Length == 0 ? "article" : slug;
    }

    /// <summary>Checks a password of a registration or a change.</summary>
    public static void CheckPassword(string? password)
    {
        if (string.IsNullOrEmpty(password))
        {
            throw ConduitErrors.Required("password");
        }

        if (password.Length < PasswordMinLength || password.Length > PasswordMaxLength)
        {
            throw ConduitErrors.Invalid("password");
        }
    }

    /// <summary>Checks a tag list and returns it without blank entries and repeats, in the order it was sent.</summary>
    public static IReadOnlyList<string> CleanTags(IEnumerable<string?>? tags)
    {
        var list = new List<string>();
        foreach (var tag in tags ?? [])
        {
            var text = tag?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                continue;
            }

            if (text.Length > TagLength)
            {
                throw ConduitErrors.Invalid("tagList");
            }

            if (!list.Contains(text, StringComparer.Ordinal))
            {
                list.Add(text);
            }
        }

        return list.Count > MaxTags ? throw ConduitErrors.Invalid("tagList") : list;
    }

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.CultureInvariant)]
    private static partial Regex EmailPattern();
}

/// <summary>Issues the access token of an account (the host owns the signing key and implements it).</summary>
public interface IAccessTokens
{
    /// <summary>A signed token for the account: <c>sub</c> is its id, <c>tenant_id</c> its tenant.</summary>
    string Issue(Account account);
}

/// <summary>An account as anyone may see it: no e-mail address.</summary>
/// <param name="Username">The username.</param>
/// <param name="Bio">The bio, or null.</param>
/// <param name="Image">The address of the image, or null.</param>
/// <param name="Following">Whether the caller follows the account (false for an anonymous caller).</param>
public sealed record ProfileView(string Username, string? Bio, string? Image, bool Following);

/// <summary>An article as the RealWorld surface shows it.</summary>
/// <param name="Id">The id.</param>
/// <param name="Slug">The slug.</param>
/// <param name="Title">The title.</param>
/// <param name="Description">The description.</param>
/// <param name="Body">The body.</param>
/// <param name="TagList">The tags, in the order they were sent.</param>
/// <param name="CreatedAt">When it was created.</param>
/// <param name="UpdatedAt">When it last changed.</param>
/// <param name="Favorited">Whether the caller favorited it.</param>
/// <param name="FavoritesCount">How many accounts favorited it.</param>
/// <param name="Author">The author's profile.</param>
public sealed record ArticleView(Guid Id, string Slug, string Title, string Description, string Body, IReadOnlyList<string> TagList, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, bool Favorited, int FavoritesCount, ProfileView Author);

/// <summary>A comment as the RealWorld surface shows it.</summary>
/// <param name="Id">The id.</param>
/// <param name="Number">The integer id of the surface.</param>
/// <param name="Body">The body.</param>
/// <param name="CreatedAt">When it was created.</param>
/// <param name="UpdatedAt">When it last changed.</param>
/// <param name="Author">The author's profile.</param>
public sealed record CommentView(Guid Id, long Number, string Body, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, ProfileView Author);

/// <summary>The filters of the article list of the RealWorld surface.</summary>
/// <param name="Tag">Only articles with this tag.</param>
/// <param name="Author">Only articles of this username.</param>
/// <param name="Favorited">Only articles this username favorited.</param>
/// <param name="Offset">How many to skip.</param>
/// <param name="Limit">How many at most.</param>
public sealed record ArticleQuery(string? Tag, string? Author, string? Favorited, int Offset, int Limit);

/// <summary>A page of articles and the number of all that match.</summary>
/// <param name="Items">The page.</param>
/// <param name="Total">How many match the filters.</param>
public sealed record ArticleViewPage(IReadOnlyList<ArticleView> Items, int Total);

/// <summary>The read side of the RealWorld surface: views that join accounts, follows, tags and favorites (counts come from queries, not stored counters).</summary>
public interface IConduitReader
{
    /// <summary>The profile of a username as <paramref name="viewer"/> sees it, or null.</summary>
    Task<ProfileView?> GetProfileAsync(string username, Guid? viewer, CancellationToken cancellationToken);

    /// <summary>One article as <paramref name="viewer"/> sees it, or null.</summary>
    Task<ArticleView?> GetArticleAsync(Guid articleId, Guid? viewer, CancellationToken cancellationToken);

    /// <summary>A page of the articles that match, newest first.</summary>
    Task<ArticleViewPage> ListArticlesAsync(ArticleQuery query, Guid? viewer, CancellationToken cancellationToken);

    /// <summary>A page of the articles of the accounts <paramref name="viewer"/> follows, newest first.</summary>
    Task<ArticleViewPage> FeedAsync(Guid viewer, int offset, int limit, CancellationToken cancellationToken);

    /// <summary>The comments of an article, oldest first.</summary>
    Task<IReadOnlyList<CommentView>> ListCommentsAsync(Guid articleId, Guid? viewer, CancellationToken cancellationToken);

    /// <summary>One comment, or null.</summary>
    Task<CommentView?> GetCommentAsync(Guid commentId, Guid? viewer, CancellationToken cancellationToken);

    /// <summary>The tags in use, the most used first.</summary>
    Task<IReadOnlyList<string>> TagsAsync(CancellationToken cancellationToken);
}

/// <summary>The grants of the application (decision 3 of the brief): every account of the tenant holds the member set, an account with the moderator flag also the moderator set; anybody else holds nothing.</summary>
public sealed class ConduitGrantStore : IGrantStore
{
    private readonly IAccountStore _accounts;

    /// <summary>Creates the store.</summary>
    public ConduitGrantStore(IAccountStore accounts)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        _accounts = accounts;
    }

    /// <inheritdoc />
    public async Task<Grants> GetGrantsAsync(Guid principalId, Guid? tenantId, CancellationToken cancellationToken)
    {
        if (tenantId is null)
        {
            return Grants.None;
        }

        var flag = await _accounts.GetModeratorFlagAsync(principalId, cancellationToken).ConfigureAwait(false);
        return flag switch
        {
            null => Grants.None,
            true => new Grants(false, ConduitPermissions.Moderator),
            false => new Grants(false, ConduitPermissions.Member),
        };
    }
}
