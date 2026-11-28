using System.Collections.Generic;
using FluentValidation;

namespace RealWorld.Conduit.Application;

/// <summary>What a client sends to create one Article. The author is the caller and the slug is made from the title.</summary>
/// <param name="Title">The title.</param>
/// <param name="Description">The description.</param>
/// <param name="Body">The body.</param>
/// <param name="TagList">The tags, in the order they are kept (the RealWorld surface only; null for none).</param>
public sealed record CreateArticle(string Title, string Description, string Body, IReadOnlyList<string>? TagList = null);

/// <summary>What a client sends to change one Article: a JSON Merge Patch, so an absent property is left alone. The slug never changes.</summary>
public sealed class UpdateArticle
{
    /// <summary>The new title, or null to leave it alone.</summary>
    public string? Title { get; init; }

    /// <summary>The new description, or null to leave it alone.</summary>
    public string? Description { get; init; }

    /// <summary>The new body, or null to leave it alone.</summary>
    public string? Body { get; init; }

    /// <summary>The new tags, or null to leave them alone (the RealWorld surface only).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<string>? TagList { get; init; }

    /// <summary>The wire names of the properties that were sent as null.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlySet<string> Cleared { get; init; } = new HashSet<string>();
}

/// <summary>The rules of a new Article.</summary>
public sealed class CreateArticleValidator : AbstractValidator<CreateArticle>
{
    /// <summary>The longest title.</summary>
    public const int TitleLength = 300;

    /// <summary>The longest description.</summary>
    public const int DescriptionLength = 1000;

    /// <summary>The longest body.</summary>
    public const int BodyLength = 100_000;

    /// <summary>Creates the validator.</summary>
    public CreateArticleValidator()
    {
        RuleFor(static e => e.Title).NotEmpty().MaximumLength(TitleLength);
        RuleFor(static e => e.Description).NotEmpty().MaximumLength(DescriptionLength);
        RuleFor(static e => e.Body).NotEmpty().MaximumLength(BodyLength);
    }
}

/// <summary>The same rules for a change.</summary>
public sealed class UpdateArticleValidator : AbstractValidator<UpdateArticle>
{
    /// <summary>Creates the validator.</summary>
    public UpdateArticleValidator()
    {
        When(static e => e.Title is not null, () => RuleFor(static e => e.Title!).NotEmpty().MaximumLength(CreateArticleValidator.TitleLength));
        When(static e => e.Description is not null, () => RuleFor(static e => e.Description!).NotEmpty().MaximumLength(CreateArticleValidator.DescriptionLength));
        When(static e => e.Body is not null, () => RuleFor(static e => e.Body!).NotEmpty().MaximumLength(CreateArticleValidator.BodyLength));
    }
}
