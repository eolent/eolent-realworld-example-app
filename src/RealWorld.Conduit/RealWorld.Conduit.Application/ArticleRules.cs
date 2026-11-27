using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Eolent.Kernel.Errors;

namespace RealWorld.Conduit.Application;

/// <summary>What a client sends to create one Article. The author is never in it: it is the caller.</summary>
/// <param name="Title">The title (required).</param>
/// <param name="Description">The description (required).</param>
/// <param name="Body">The body (required).</param>
/// <param name="TagList">The tags, in the order to keep; null or absent is none.</param>
public sealed record CreateArticle(string? Title, string? Description, string? Body, IReadOnlyList<string>? TagList = null);

/// <summary>What a client sends to change one Article: a merge patch, so an absent property is left alone. The slug and the author never change.</summary>
public sealed class UpdateArticle
{
    /// <summary>The new title, or null to leave it alone. The slug stays as it was.</summary>
    public string? Title { get; init; }

    /// <summary>The new description, or null to leave it alone.</summary>
    public string? Description { get; init; }

    /// <summary>The new body, or null to leave it alone.</summary>
    public string? Body { get; init; }

    /// <summary>The new tags in their order (replacing all of them; empty removes them), or null to leave them alone.</summary>
    public IReadOnlyList<string>? TagList { get; init; }

    /// <summary>The wire names of the properties that were sent as null: every property of an article is required, so each of them is refused.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlySet<string> Cleared { get; init; } = new HashSet<string>();
}

/// <summary>The rules of an article, in one place for both surfaces.</summary>
public static class ArticleRules
{
    /// <summary>The longest title.</summary>
    public const int TitleLength = 200;

    /// <summary>The longest description.</summary>
    public const int DescriptionLength = 1000;

    /// <summary>The longest body.</summary>
    public const int BodyLength = 100_000;

    /// <summary>The longest tag.</summary>
    public const int TagLength = 100;

    /// <summary>The most tags of one article.</summary>
    public const int MaxTags = 20;

    /// <summary>The longest slug: the kebab-cased title cut to <see cref="SlugBaseLength"/>, a hyphen and the suffix.</summary>
    public const int SlugLength = SlugBaseLength + 1 + SlugSuffixLength;

    /// <summary>The longest kebab-cased title in a slug.</summary>
    public const int SlugBaseLength = 120;

    /// <summary>The characters of the id that end a slug.</summary>
    public const int SlugSuffixLength = 8;

    /// <summary>
    /// The slug of a new article: the title in lower-case ASCII words joined by hyphens (accents dropped), then a hyphen and the last characters of the id (random in a UUIDv7). Two articles with one title
    /// therefore get two slugs without a lookup that a concurrent create could race; the unique index is the guard.
    /// </summary>
    public static string Slug(string title, Guid id)
    {
        ArgumentNullException.ThrowIfNull(title);
        var builder = new StringBuilder();
        var hyphen = false;
        foreach (var c in title.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsAsciiLetterOrDigit(c))
            {
                if (hyphen && builder.Length > 0)
                {
                    builder.Append('-');
                }

                hyphen = false;
                builder.Append(char.ToLowerInvariant(c));
                if (builder.Length >= SlugBaseLength)
                {
                    break;
                }
            }
            else
            {
                hyphen = true;
            }
        }

        var baseSlug = builder.Length == 0 ? "article" : builder.ToString().TrimEnd('-');
        var suffix = id.ToString("N")[^SlugSuffixLength..];
        return baseSlug + "-" + suffix;
    }

    /// <summary>The tags as they are kept: trimmed, the first of repeated ones (ordinal), in the order sent. A blank, too long or too many is invalid (the field <c>tagList</c>).</summary>
    public static IReadOnlyList<string> NormalizeTags(IReadOnlyList<string> tags, List<ValidationItem> items)
    {
        ArgumentNullException.ThrowIfNull(tags);
        ArgumentNullException.ThrowIfNull(items);
        var kept = new List<string>();
        foreach (var raw in tags)
        {
            var tag = raw?.Trim();
            if (string.IsNullOrEmpty(tag) || tag.Length > TagLength)
            {
                items.Add(ValidationItem.Invalid("/tagList"));
                return [];
            }

            if (!kept.Contains(tag, StringComparer.Ordinal))
            {
                kept.Add(tag);
            }
        }

        if (kept.Count > MaxTags)
        {
            items.Add(ValidationItem.Invalid("/tagList"));
            return [];
        }

        return kept;
    }

    /// <summary>The items of a new article.</summary>
    internal static void CheckCreate(CreateArticle request, List<ValidationItem> items)
    {
        AccountRules.CheckRequired(items, "title", request.Title, TitleLength);
        AccountRules.CheckRequired(items, "description", request.Description, DescriptionLength);
        AccountRules.CheckRequired(items, "body", request.Body, BodyLength);
    }

    /// <summary>The items of a change.</summary>
    internal static void CheckUpdate(UpdateArticle change, List<ValidationItem> items)
    {
        foreach (var name in new[] { "title", "description", "body" })
        {
            if (change.Cleared.Contains(name))
            {
                items.Add(ValidationItem.Required("/" + name));
            }
        }

        if (change.Cleared.Contains("tagList"))
        {
            items.Add(ValidationItem.Invalid("/tagList"));
        }

        if (change.Title is not null)
        {
            AccountRules.CheckRequired(items, "title", change.Title, TitleLength);
        }

        if (change.Description is not null)
        {
            AccountRules.CheckRequired(items, "description", change.Description, DescriptionLength);
        }

        if (change.Body is not null)
        {
            AccountRules.CheckRequired(items, "body", change.Body, BodyLength);
        }
    }
}
