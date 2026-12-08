using System.Security.Claims;
using System.Text;
using System.Globalization;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace PsyPath.Api;

public class JwtOptions
{
    public string Key { get; set; } = "";
    public string Issuer { get; set; } = "psypath";
    public int Days { get; set; } = 30;
}

public class Tokens(JwtOptions options)
{
    readonly JsonWebTokenHandler handler = new();
    readonly SigningCredentials credentials = new(
        new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.Key)), SecurityAlgorithms.HmacSha256);

    public string Create(long userId, string role, long sessionVersion = 0, long lessonProgressVersion = 0) =>
        handler.CreateToken(new SecurityTokenDescriptor
    {
        Issuer = options.Issuer,
        Audience = options.Issuer,
        Expires = DateTime.UtcNow.AddDays(options.Days),
        Claims = new Dictionary<string, object>
        {
            ["sub"] = userId.ToString(), ["role"] = role, ["session_version"] = sessionVersion,
            ["lesson_progress_version"] = lessonProgressVersion
        },
        SigningCredentials = credentials
    });
}

public static class ClaimsExtensions
{
    public static long UserId(this ClaimsPrincipal user) => long.Parse(user.FindFirstValue("sub")!);
    public static long LessonProgressVersion(this ClaimsPrincipal user) =>
        long.TryParse(user.FindFirstValue("lesson_progress_version"), NumberStyles.None, CultureInfo.InvariantCulture,
            out long version) ? version : 0;
}
