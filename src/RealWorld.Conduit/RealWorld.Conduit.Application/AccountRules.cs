using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Eolent.Kernel.Errors;

namespace RealWorld.Conduit.Application;

/// <summary>What a person sends to register. Every field is required; the moderator flag is not here on purpose (an account is never registered as a moderator).</summary>
/// <param name="Username">The username.</param>
/// <param name="Email">The e-mail address.</param>
/// <param name="Password">The password, in clear: it is hashed and never kept.</param>
public sealed record Registration(string? Username, string? Email, string? Password);

/// <summary>What a person sends to sign in.</summary>
/// <param name="Email">The e-mail address.</param>
/// <param name="Password">The password.</param>
public sealed record Credentials(string? Email, string? Password);

/// <summary>A change of one account: a merge patch, so an absent property is left alone. The moderator flag is not here on purpose: only the action <c>set-moderator</c> changes it.</summary>
public sealed class UpdateAccount
{
    /// <summary>The new username, or null to leave it alone.</summary>
    public string? Username { get; init; }

    /// <summary>The new e-mail address, or null to leave it alone.</summary>
    public string? Email { get; init; }

    /// <summary>The new bio, or null to leave it alone; an empty text clears it.</summary>
    public string? Bio { get; init; }

    /// <summary>The new image, or null to leave it alone; an empty text clears it.</summary>
    public string? Image { get; init; }

    /// <summary>The new password, in clear, or null to leave it alone.</summary>
    public string? Password { get; init; }

    /// <summary>The wire names of the properties that were sent as null: they clear an optional field and are refused for a required one.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlySet<string> Cleared { get; init; } = new HashSet<string>();
}

/// <summary>The rules of an account, in one place for both surfaces.</summary>
public static partial class AccountRules
{
    /// <summary>The longest username.</summary>
    public const int UsernameLength = 100;

    /// <summary>The longest e-mail address (RFC 5321).</summary>
    public const int EmailLength = 254;

    /// <summary>The longest bio.</summary>
    public const int BioLength = 4000;

    /// <summary>The longest image address.</summary>
    public const int ImageLength = 2000;

    /// <summary>The shortest password (NIST SP 800-63B, section 5.1.1.2).</summary>
    public const int PasswordMinLength = 8;

    /// <summary>The longest password accepted (at least 64 must be, NIST SP 800-63B); a limit keeps the cost of a hash bounded.</summary>
    public const int PasswordMaxLength = 256;

    /// <summary>The stored form of an e-mail address: trimmed and lower case, so one address cannot be registered twice in two spellings.</summary>
    public static string NormalizeEmail(string email)
    {
        ArgumentNullException.ThrowIfNull(email);
        return email.Trim().ToLowerInvariant();
    }

    /// <summary>Whether the text looks like an e-mail address: one <c>@</c>, something before it and a dotted domain after it, no spaces.</summary>
    public static bool IsEmail(string email) => EmailShape().IsMatch((email ?? string.Empty).Trim());

    /// <summary>The items of a required text: blank is Required, too long or of a bad shape is Invalid.</summary>
    internal static void CheckRequired(List<ValidationItem> items, string name, string? value, int maxLength, Func<string, bool>? shape = null)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            items.Add(ValidationItem.Required("/" + name));
        }
        else if (value.Length > maxLength || (shape is not null && !shape(value)))
        {
            items.Add(ValidationItem.Invalid("/" + name));
        }
    }

    /// <summary>The items of a password: blank is Required, shorter than 8 or longer than the limit is Invalid.</summary>
    internal static void CheckPassword(List<ValidationItem> items, string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            items.Add(ValidationItem.Required("/password"));
        }
        else if (value.Length < PasswordMinLength || value.Length > PasswordMaxLength)
        {
            items.Add(ValidationItem.Invalid("/password"));
        }
    }

    /// <summary>Throws the validation error of the items, if there are any.</summary>
    internal static void ThrowIfAny(List<ValidationItem> items)
    {
        if (items.Count > 0)
        {
            throw new EolentValidationException(items);
        }
    }

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s.]+$", RegexOptions.CultureInvariant)]
    private static partial Regex EmailShape();
}
