using System.Collections.Generic;
using FluentValidation;

namespace RealWorld.Conduit.Application;

/// <summary>A registration: the only way an account is made.</summary>
/// <param name="Username">The username.</param>
/// <param name="Email">The e-mail address.</param>
/// <param name="Password">The password (only its hash is kept).</param>
public sealed record RegisterAccount(string? Username, string? Email, string? Password);

/// <summary>A sign-in.</summary>
/// <param name="Email">The e-mail address.</param>
/// <param name="Password">The password.</param>
public sealed record SignIn(string? Email, string? Password);

/// <summary>
/// What a client sends to change one Account: a JSON Merge Patch, so an absent property is left alone. It has no moderator flag: the flag is changed only by <c>set-moderator</c>.
/// The password is changed only by the account itself (<c>PUT /api/user</c>); the native patch has no password.
/// </summary>
public sealed class UpdateAccount
{
    /// <summary>The new username, or null to leave it alone.</summary>
    public string? Username { get; init; }

    /// <summary>The new email, or null to leave it alone.</summary>
    public string? Email { get; init; }

    /// <summary>The new bio, or null to leave it alone; an empty text clears it.</summary>
    public string? Bio { get; init; }

    /// <summary>The new image, or null to leave it alone; an empty text clears it.</summary>
    public string? Image { get; init; }

    /// <summary>The new password, or null to leave it alone (the account itself only).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Password { get; init; }

    /// <summary>The wire names of the properties that were sent as null.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlySet<string> Cleared { get; init; } = new HashSet<string>();
}

/// <summary>The lengths of the fields of an account.</summary>
public sealed class UpdateAccountValidator : AbstractValidator<UpdateAccount>
{
    /// <summary>The longest username.</summary>
    public const int UsernameLength = 100;

    /// <summary>The longest email.</summary>
    public const int EmailLength = 254;

    /// <summary>The longest bio.</summary>
    public const int BioLength = 2000;

    /// <summary>The longest image.</summary>
    public const int ImageLength = 1000;

    /// <summary>Creates the validator.</summary>
    public UpdateAccountValidator()
    {
        When(static e => e.Username is not null, () => RuleFor(static e => e.Username!).NotEmpty().MaximumLength(UsernameLength));
        When(static e => e.Email is not null, () => RuleFor(static e => e.Email!).NotEmpty().MaximumLength(EmailLength));
        RuleFor(static e => e.Bio).MaximumLength(BioLength);
        RuleFor(static e => e.Image).MaximumLength(ImageLength);
    }
}
