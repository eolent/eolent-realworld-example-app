using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;

namespace RealWorld.Conduit.Application;

/// <summary>The permissions of the module (declared in <c>module.json</c>) and the two sets the grant store hands out: every account holds the member set, a moderator also the moderator set.</summary>
public static class ConduitPermissions
{
    /// <summary>Read articles.</summary>
    public const string ArticlesRead = "Conduit.Articles.Read";

    /// <summary>Write articles (the author is the caller).</summary>
    public const string ArticlesCreate = "Conduit.Articles.Create";

    /// <summary>Change own articles.</summary>
    public const string ArticlesUpdate = "Conduit.Articles.Update";

    /// <summary>Delete own articles.</summary>
    public const string ArticlesDelete = "Conduit.Articles.Delete";

    /// <summary>With <see cref="ArticlesDelete"/>: delete another's article.</summary>
    public const string ArticlesModerate = "Conduit.Articles.Moderate";

    /// <summary>Read comments.</summary>
    public const string CommentsRead = "Conduit.Comments.Read";

    /// <summary>Write comments.</summary>
    public const string CommentsCreate = "Conduit.Comments.Create";

    /// <summary>Delete own comments.</summary>
    public const string CommentsDelete = "Conduit.Comments.Delete";

    /// <summary>With <see cref="CommentsDelete"/>: delete another's comment.</summary>
    public const string CommentsModerate = "Conduit.Comments.Moderate";

    /// <summary>Read accounts with their e-mail addresses (native API).</summary>
    public const string AccountsRead = "Conduit.Accounts.Read";

    /// <summary>Change another account (native API).</summary>
    public const string AccountsUpdate = "Conduit.Accounts.Update";

    /// <summary>Promote or demote a moderator (native API).</summary>
    public const string AccountsSetModerator = "Conduit.Accounts.SetModerator";

    /// <summary>What every account holds.</summary>
    public static readonly FrozenSet<string> Member = new[] { ArticlesRead, ArticlesCreate, ArticlesUpdate, ArticlesDelete, CommentsRead, CommentsCreate, CommentsDelete }.ToFrozenSet();

    /// <summary>What an account with the moderator flag holds: the member set and the moderation and account permissions.</summary>
    public static readonly FrozenSet<string> Moderator = Member.Concat([ArticlesModerate, CommentsModerate, AccountsRead, AccountsUpdate, AccountsSetModerator]).ToFrozenSet();

    /// <summary>The set of an account.</summary>
    public static IReadOnlySet<string> For(bool isModerator) => isModerator ? Moderator : Member;
}
