using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace PsyPath.Api;

public record PasswordResetRequest(string? Login, string? Code, string? Password);

public sealed class PasswordRecovery(NpgsqlDataSource db, ILogger<PasswordRecovery> log)
{
    const int CodeLength = 24;
    const int MaxAttempts = 5;

    public static void Map(WebApplication app)
    {
        var routes = app.MapGroup("/api");
        routes.AddEndpointFilter((context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return context.HttpContext.Request.IsHttps
                ? next(context)
                : ValueTask.FromResult<object?>(Errors.Bad("Для восстановления пароля требуется HTTPS"));
        });
        routes.MapPost("/admin/users/{id:long}/password-reset",
                (long id, ClaimsPrincipal me, PasswordRecovery recovery, CancellationToken cancel) =>
                    recovery.Issue(id, me.UserId(), cancel))
            .RequireAuthorization("admin").RequireRateLimiting("password-issue");
        routes.MapPost("/auth/reset-password",
                (PasswordResetRequest req, PasswordRecovery recovery, CancellationToken cancel) => recovery.Reset(req, cancel))
            .RequireRateLimiting("auth");
    }

    async Task<IResult> Issue(long id, long actor, CancellationToken cancel)
    {
        await using var conn = await db.OpenConnectionAsync(cancel);
        await using var tx = await conn.BeginTransactionAsync(cancel);
        await using var target = new NpgsqlCommand("select role from psypath.users where id = $1 for update", conn, tx);
        target.Parameters.AddWithValue(id);
        if (await target.ExecuteScalarAsync(cancel) is not string role) return Errors.NotFound("Пользователь не найден");
        if (role == "admin") return Errors.Forbidden("Для администратора требуется отдельное восстановление");

        string code = Convert.ToHexString(RandomNumberGenerator.GetBytes(CodeLength / 2));
        await using var issue = new NpgsqlCommand("""
            insert into psypath.password_resets (user_id, code_hash, issued_at, expires_at)
            values ($1, $2, statement_timestamp(), statement_timestamp() + interval '15 minutes')
            on conflict (user_id) do update set
                code_hash = excluded.code_hash, issued_at = excluded.issued_at, expires_at = excluded.expires_at,
                failed_attempts = 0, used_at = null
            where psypath.password_resets.issued_at <= excluded.issued_at - interval '1 minute'
            returning expires_at
            """, conn, tx);
        issue.Parameters.AddWithValue(id);
        issue.Parameters.AddWithValue(Digest(code));
        if (await issue.ExecuteScalarAsync(cancel) is not DateTime expiresAt)
            return Errors.Conflict("Новый код можно выдать через минуту после предыдущего");

        await tx.CommitAsync(cancel);
        log.LogInformation("Password recovery code issued by account {ActorId} for account {TargetId}", actor, id);
        return Results.Ok(new { code, expiresAt });
    }

    async Task<IResult> Reset(PasswordResetRequest req, CancellationToken cancel)
    {
        string login = (req.Login ?? "").Trim();
        string code = (req.Code ?? "").Trim().ToUpperInvariant();
        string password = req.Password ?? "";
        if (password.Length < 6 || Encoding.UTF8.GetByteCount(password) > 72 || password.Contains('\0'))
            return Errors.Bad("Новый пароль должен быть от 6 символов и занимать не больше 72 байт");
        if (login.Length is < 3 or > 32 || code.Length != CodeLength)
            return InvalidCode();

        await using var conn = await db.OpenConnectionAsync(cancel);
        await using var tx = await conn.BeginTransactionAsync(cancel);
        await using var target = new NpgsqlCommand("""
            select id, password_hash from psypath.users
            where lower(login) = lower($1) and role <> 'admin' and not is_blocked for update
            """, conn, tx);
        target.Parameters.AddWithValue(login);
        long id;
        string currentHash;
        await using (var user = await target.ExecuteReaderAsync(cancel))
        {
            if (!await user.ReadAsync(cancel)) return InvalidCode();
            id = user.GetInt64(0);
            currentHash = user.GetString(1);
        }

        await using var read = new NpgsqlCommand("""
            select code_hash from psypath.password_resets
            where user_id = $1 and used_at is null and expires_at > clock_timestamp() and failed_attempts < $2
            """, conn, tx);
        read.Parameters.AddWithValue(id);
        read.Parameters.AddWithValue(MaxAttempts);
        if (await read.ExecuteScalarAsync(cancel) is not byte[] digest) return InvalidCode();

        if (!CryptographicOperations.FixedTimeEquals(Digest(code), digest))
        {
            await using var attempt = new NpgsqlCommand("""
                update psypath.password_resets set failed_attempts = failed_attempts + 1 where user_id = $1
                """, conn, tx);
            attempt.Parameters.AddWithValue(id);
            await attempt.ExecuteNonQueryAsync(cancel);
            await tx.CommitAsync(cancel);
            return InvalidCode();
        }
        if (BCrypt.Net.BCrypt.Verify(password, currentHash))
            return Errors.Bad("Выбери пароль, который отличается от текущего");

        await using var redeem = new NpgsqlCommand("""
            update psypath.password_resets set used_at = clock_timestamp()
            where user_id = $1 and expires_at > clock_timestamp()
            """, conn, tx);
        redeem.Parameters.AddWithValue(id);
        if (await redeem.ExecuteNonQueryAsync(cancel) != 1) return InvalidCode();

        await using var change = new NpgsqlCommand("""
            update psypath.users set password_hash = $2, session_version = session_version + 1 where id = $1
            """, conn, tx);
        change.Parameters.AddWithValue(id);
        change.Parameters.AddWithValue(BCrypt.Net.BCrypt.HashPassword(password, 11));
        await change.ExecuteNonQueryAsync(cancel);
        await tx.CommitAsync(cancel);

        log.LogInformation("Password reset completed for account {TargetId}", id);
        return Results.Ok(new { saved = true });
    }

    static byte[] Digest(string code) => SHA256.HashData(Encoding.UTF8.GetBytes(code));
    static IResult InvalidCode() => Errors.Bad("Код недействителен. Проверь его или попроси администратора выдать новый.");
}
