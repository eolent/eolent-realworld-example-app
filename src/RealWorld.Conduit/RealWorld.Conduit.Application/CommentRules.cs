using FluentValidation;

namespace RealWorld.Conduit.Application;

/// <summary>What a client sends to create one Comment. The author is the caller.</summary>
/// <param name="ArticleId">The article it comments on.</param>
/// <param name="Body">The body.</param>
public sealed record CreateComment(System.Guid ArticleId, string Body);

/// <summary>The rules of a new Comment.</summary>
public sealed class CreateCommentValidator : AbstractValidator<CreateComment>
{
    /// <summary>The longest body.</summary>
    public const int BodyLength = 20_000;

    /// <summary>Creates the validator.</summary>
    public CreateCommentValidator()
    {
        RuleFor(static e => e.ArticleId).NotEmpty();
        RuleFor(static e => e.Body).NotEmpty().MaximumLength(BodyLength);
    }
}
