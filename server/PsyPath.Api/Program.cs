using System.Text;
using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using PsyPath.Api;

var builder = WebApplication.CreateBuilder(args);

var connString = builder.Configuration.GetConnectionString("Db");
if (string.IsNullOrWhiteSpace(connString))
    throw new InvalidOperationException("Не задана строка подключения ConnectionStrings:Db (appsettings.Development.json или переменная ConnectionStrings__Db)");

var jwt = builder.Configuration.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
if (jwt.Key.Length < 32)
    throw new InvalidOperationException("Jwt:Key должен быть не короче 32 символов");

builder.Services.AddSingleton(NpgsqlDataSource.Create(connString));
builder.Services.AddSingleton(jwt);
builder.Services.AddSingleton<Tokens>();
builder.Services.AddSingleton<PasswordRecovery>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        // claims остаются как в токене: "sub" и "role"
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Issuer,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
            NameClaimType = "sub",
            RoleClaimType = "role"
        };
        o.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                if (!long.TryParse(context.Principal?.FindFirstValue("sub"), out var id))
                {
                    context.Fail("Invalid account");
                    return;
                }
                var versionClaim = context.Principal?.FindFirstValue("session_version") ?? "0";
                if (!long.TryParse(versionClaim, NumberStyles.None, CultureInfo.InvariantCulture, out var version))
                {
                    context.Fail("Invalid session version");
                    return;
                }
                var db = context.HttpContext.RequestServices.GetRequiredService<NpgsqlDataSource>();
                await using var cmd = db.CreateCommand("select session_version from psypath.users where id = $1");
                cmd.Parameters.AddWithValue(id);
                if (await cmd.ExecuteScalarAsync(context.HttpContext.RequestAborted) is not long current || current != version)
                    context.Fail("Session expired");
            }
        };
    });
builder.Services.AddRoleAuthorization();

// не больше 10 попыток входа и регистрации в минуту с одного адреса
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("password-issue", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.User.FindFirstValue("sub") ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

if (builder.Configuration["TrustedProxy:Address"] is { Length: > 0 } proxyAddress)
{
    var forwarded = new ForwardedHeadersOptions
    {
        ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
    };
    forwarded.KnownNetworks.Clear();
    forwarded.KnownProxies.Clear();
    forwarded.KnownProxies.Add(IPAddress.Parse(proxyAddress));
    app.UseForwardedHeaders(forwarded);
}

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapGet("/api/health", async (NpgsqlDataSource db) =>
{
    await using var cmd = db.CreateCommand("select max(version) from psypath.schema_version");
    return Results.Ok(new { status = "ok", schema = await cmd.ExecuteScalarAsync() });
});

app.MapAuth();
PasswordRecovery.Map(app);
app.MapMe();
app.MapContent();
app.MapAdmin();
app.MapPromo();

app.Run();
