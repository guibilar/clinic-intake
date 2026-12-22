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
