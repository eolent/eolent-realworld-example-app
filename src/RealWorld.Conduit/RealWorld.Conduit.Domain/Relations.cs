using System;
using Eolent.Kernel.Tenants;

namespace RealWorld.Conduit.Domain;

/// <summary>One tag of an article, at its position in the list the author sent (a join table, no native endpoint).</summary>
public sealed class ArticleTag : ITenantScoped
{
    /// <summary>The identifier of the row.</summary>
    public Guid Id { get; set; }

    /// <summary>The article.</summary>
    public Guid ArticleId { get; set; }

    /// <summary>The position of the tag in the article's list, from zero.</summary>
    public int Position { get; set; }

    /// <summary>The tenant the row belongs to; the data layer stamps it.</summary>
    public Guid TenantId { get; set; }

    /// <summary>The tag.</summary>
    public string Name { get; set; } = string.Empty;
}

/// <summary>An account's favorite article (a join table, no native endpoint).</summary>
public sealed class Favorite : ITenantScoped
{
    /// <summary>The account that favorited.</summary>
    public Guid AccountId { get; set; }

    /// <summary>The article.</summary>
    public Guid ArticleId { get; set; }

    /// <summary>The tenant the row belongs to; the data layer stamps it.</summary>
    public Guid TenantId { get; set; }

    /// <summary>When it was favorited.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>An account that follows another (a join table, no native endpoint).</summary>
public sealed class Follow : ITenantScoped
{
    /// <summary>The account that follows.</summary>
    public Guid FollowerId { get; set; }

    /// <summary>The account that is followed.</summary>
    public Guid FolloweeId { get; set; }

    /// <summary>The tenant the row belongs to; the data layer stamps it.</summary>
    public Guid TenantId { get; set; }

    /// <summary>When the follow began.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}
