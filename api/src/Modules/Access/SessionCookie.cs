using System.Buffers;
using System.Buffers.Text;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;

namespace ClinicIntake.Modules.Access;

/// <param name="Secure">False only where the system has no HTTPS, such as on a development machine.</param>
public sealed record CookieSettings(bool Secure);

/// <summary>A cookie with a random token. The server stores only the hash of the token.</summary>
public sealed class SessionCookie(string name, SameSiteMode sameSite)
{
    private const int TokenBytes = 32;

    /// <summary>The hash of the token in this request, or null without a readable one.</summary>
    public byte[]? ReadHash(HttpRequest request)
    {
        Span<byte> token = stackalloc byte[TokenBytes];
        return request.Cookies[name] is { Length: <= 64 } text
            && Base64Url.DecodeFromChars(text, token, out _, out var length) == OperationStatus.Done
            && length == TokenBytes
                ? SHA256.HashData(token)
                : null;
    }

    public static (string Token, byte[] Hash) CreateToken()
    {
        var token = RandomNumberGenerator.GetBytes(TokenBytes);
        return (Base64Url.EncodeToString(token), SHA256.HashData(token));
    }

    public void Send(HttpResponse response, string token, DateTimeOffset expiresAt, CookieSettings settings) =>
        response.Cookies.Append(name, token, Options(settings, expiresAt));

    public void Delete(HttpResponse response, CookieSettings settings) =>
        response.Cookies.Delete(name, Options(settings, expiresAt: null));

    private CookieOptions Options(CookieSettings settings, DateTimeOffset? expiresAt) => new()
    {
        HttpOnly = true,
        Secure = settings.Secure,
        SameSite = sameSite,
        Path = "/api",
        Expires = expiresAt,
        IsEssential = true,
    };
}
