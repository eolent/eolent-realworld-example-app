using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using Eolent.Kernel.AspNetCore;
using Eolent.Kernel.Errors;
using Microsoft.AspNetCore.Http;

namespace RealWorld.Conduit.Api;

/// <summary>The helpers the native operations share: keyset positions and the reading of a merge patch.</summary>
internal static class Native
{
    public static (DateTimeOffset CreatedAt, Guid Id)? Position(ListCursorCodec codec, string purpose, ListRequest request)
    {
        if (request.Cursor is null)
        {
            return null;
        }

        var position = codec.Decode(purpose, request, request.Cursor);
        if (position is null || position.Count != 2 || !Guid.TryParse(position[1], out var id)
            || !DateTimeOffset.TryParse(position[0], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var created))
        {
            throw new EolentValidationException([ValidationItem.InvalidParameter("cursor")]);
        }

        return (created, id);
    }

    public static ListRequest Parse(HttpRequest request, ListQuerySpec spec)
    {
        var parsed = ListQueryParser.Parse(request, spec);
        var sort = parsed.Sort[0];
        if (parsed.Sort.Count > 1 || sort.Property != "createdAt" || !sort.Descending)
        {
            throw new EolentValidationException([ValidationItem.InvalidParameter("sort")]);
        }

        return parsed;
    }

    public static string Cursor(ListCursorCodec codec, string purpose, ListRequest request, DateTimeOffset createdAt, Guid id)
        => codec.Encode(purpose, request, [createdAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture), id.ToString()]);

    public static string? ReadText(JsonElement patch, string name, HashSet<string> cleared)
    {
        if (!patch.TryGetProperty(name, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            cleared.Add(name);
            return null;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : throw new EolentValidationException([ValidationItem.Invalid("/" + name)]);
    }

    public static Guid ParseId(string text) => Guid.TryParse(text, out var id) ? id : throw EolentException.NotFound();
}
