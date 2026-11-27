using System;
using System.Collections.Generic;
using Eolent.Kernel.Errors;

namespace RealWorld.Conduit.Application;

/// <summary>What a client sends to write a comment on the native API: the article and the body. The author is the caller.</summary>
/// <param name="ArticleId">The article (required; one of the current tenant).</param>
/// <param name="Body">The body (required).</param>
public sealed record CreateComment(Guid? ArticleId, string? Body);

/// <summary>The rules of a comment, for both surfaces: a body that is blank is <c>Required</c> ("can't be blank" on the RealWorld surface), a longer one than <see cref="BodyLength"/> is <c>Invalid</c>.</summary>
public static class CommentRules
{
    /// <summary>The longest body.</summary>
    public const int BodyLength = 20_000;

    /// <summary>The items of a new comment.</summary>
    public static void CheckCreate(CreateComment request, List<ValidationItem> items)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(items);
        if (request.ArticleId is null || request.ArticleId == Guid.Empty)
        {
            items.Add(ValidationItem.Required("/articleId"));
        }

        AccountRules.CheckRequired(items, "body", request.Body, BodyLength);
    }
}
