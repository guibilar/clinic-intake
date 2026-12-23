using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace ClinicIntake.Modules.Access;

/// <summary>The errors that all modules share.</summary>
public static class Problems
{
    /// <summary>Bounds the size of an error response.</summary>
    public const int MaxErrors = 100;

    public static ProblemHttpResult Of(int status, string code, params KeyValuePair<string, object?>[] more) =>
        TypedResults.Problem(statusCode: status, extensions: [new("code", code), .. more]);

    public static ProblemHttpResult NotFound() => Of(StatusCodes.Status404NotFound, "not_found");

    /// <summary>The public demo limits what one visitor can store.</summary>
    public static ProblemHttpResult WorkspaceFull() => Of(StatusCodes.Status409Conflict, "workspace_full");
    public static ProblemHttpResult OldRevision() => Of(StatusCodes.Status412PreconditionFailed, "old_revision");

    /// <summary>A rule is broken. Each error has a code and the item, never the rejected value.</summary>
    public static ProblemHttpResult Rejected<T>(string code, IEnumerable<T> errors) =>
        Of(StatusCodes.Status422UnprocessableEntity, code, new KeyValuePair<string, object?>(
            "errors", errors.Take(MaxErrors).ToList()));
}

/// <summary>Stops one person from silently overwriting the change of another one.</summary>
public static class Revisions
{
    /// <summary>With the ID, because two records can have the same revision.</summary>
    public static string TagOf(Guid id, int revision) =>
        string.Create(CultureInfo.InvariantCulture, $"\"{id:N}-{revision}\"");

    /// <summary>Null when the request names the current revision.</summary>
    public static ProblemHttpResult? Check(HttpRequest request, string current)
    {
        var tags = request.GetTypedHeaders().IfMatch;
        if (tags.Count == 0)
        {
            return Problems.Of(StatusCodes.Status428PreconditionRequired, "revision_required");
        }
        // A proxy that compresses a response marks its tag as weak. The revision in it is still exact.
        return tags is [var tag] && tag.Tag == current ? null : Problems.OldRevision();
    }
}

/// <summary>One part of a list, with the newest entry first.</summary>
/// <param name="Next">The <c>cursor</c> of the next part. Missing in the last one.</param>
public sealed record Page<T>(List<T> Items, string? Next);

/// <summary>
/// The last entry that a client has. New entries do not move the ones after it, so a client gets each entry once.
/// </summary>
public readonly record struct PageCursor(DateTimeOffset Time, Guid Id)
{
    private const int DefaultSize = 50;
    private const int MaxSize = 100;

    /// <summary>The number of entries that a client gets when it asks for this many.</summary>
    public static int SizeOf(int? limit) => Math.Clamp(limit ?? DefaultSize, 1, MaxSize);

    /// <param name="rows">One more row than the size of the page, if there is one.</param>
    /// <param name="size">The size of the page.</param>
    /// <param name="cursorOf">The place of a row in the list.</param>
    public static Page<T> PageOf<T>(List<T> rows, int size, Func<T, PageCursor> cursorOf) => rows.Count > size
        ? new Page<T>(rows[..size], cursorOf(rows[size - 1]).ToString())
        : new Page<T>(rows, null);

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Time.UtcTicks}-{Id:N}");

    public static bool TryParse(string? text, IFormatProvider? provider, out PageCursor cursor)
    {
        cursor = default;
        if (text?.Split('-') is not [var ticks, var id]
            || !long.TryParse(ticks, NumberStyles.None, CultureInfo.InvariantCulture, out var time)
            || time > DateTime.MaxValue.Ticks
            || !Guid.TryParseExact(id, "N", out var last))
        {
            return false;
        }
        cursor = new PageCursor(new DateTimeOffset(time, TimeSpan.Zero), last);
        return true;
    }
}
