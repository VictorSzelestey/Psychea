using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

namespace PsyPath.Api;

public record LessonResultRequest(string LessonId, int Accuracy, int Mistakes, int Xp, long? LessonProgressVersion = null);
public record QuestionnaireResultRequest(string QuestionnaireId, string Headline, JsonElement Scores);
public record DeleteRequest(string Password);
public record TopRequest(bool Hidden);

public static class MeEndpoints
{
    public static void MapMe(this WebApplication app)
    {
        var g = app.MapGroup("/api/me").RequireAuthorization("account");
        g.MapGet("/", Get);
        g.MapGet("/island-access", GetIslandAccess);
        g.MapPut("/progress", PutProgress);
        g.MapPost("/lessons", PostLesson);
        g.MapPost("/questionnaires", PostQuestionnaire);
        g.MapGet("/top", Top);
        g.MapPut("/top", PutTop);
        // пароль проверяется, поэтому тот же лимит попыток, что у входа
        g.MapPost("/delete", DeleteAccount).RequireRateLimiting("auth");
    }

    // удаление аккаунта: профиль, прогресс и результаты (каскадом); правки контента остаются без автора
    static async Task<IResult> DeleteAccount(DeleteRequest req, ClaimsPrincipal me, NpgsqlDataSource db, CancellationToken cancel)
    {
        long id = me.UserId();
        await using (var cmd = db.CreateCommand("select password_hash from psypath.users where id = $1"))
        {
            cmd.Parameters.AddWithValue(id);
            if (await cmd.ExecuteScalarAsync(cancel) is not string hash) return Errors.NotFound("Пользователь не найден");
            if (!BCrypt.Net.BCrypt.Verify(req.Password ?? "", hash)) return Errors.Forbidden("Неверный пароль");
        }
        return await RemoveAccount(id, null, db, cancel);
    }

    internal static async Task<IResult> RemoveAccount(long id, long? administrator, NpgsqlDataSource db, CancellationToken cancel)
    {
        await using var conn = await db.OpenConnectionAsync(cancel);
        await using var tx = await conn.BeginTransactionAsync(cancel);
        // Оба маршрута удаления используют один замок, чтобы два запроса не удалили последних администраторов.
        await using (var gate = new NpgsqlCommand("select pg_advisory_xact_lock(hashtext('psypath.delete-account')::bigint)", conn, tx))
            await gate.ExecuteNonQueryAsync(cancel);

        if (administrator is long actor)
        {
            await using var allowed = new NpgsqlCommand("""
                select exists(select 1 from psypath.users where id = $1 and role = 'admin' and not is_blocked)
                """, conn, tx);
            allowed.Parameters.AddWithValue(actor);
            if (await allowed.ExecuteScalarAsync(cancel) is not true) return Errors.Forbidden("Нет доступа");
        }

        await using var target = new NpgsqlCommand("select role from psypath.users where id = $1 for update", conn, tx);
        target.Parameters.AddWithValue(id);
        if (await target.ExecuteScalarAsync(cancel) is not string role) return Errors.NotFound("Пользователь не найден");
        if (role == "admin")
        {
            await using var others = new NpgsqlCommand("""
                select exists(select 1 from psypath.users where id <> $1 and role = 'admin' and not is_blocked)
                """, conn, tx);
            others.Parameters.AddWithValue(id);
            if (await others.ExecuteScalarAsync(cancel) is not true)
                return Errors.Conflict("Это единственный админ. Сначала назначь другого админа.");
        }

        await using var del = new NpgsqlCommand("delete from psypath.users where id = $1", conn, tx);
        del.Parameters.AddWithValue(id);
        await del.ExecuteNonQueryAsync(cancel);
        await tx.CommitAsync(cancel);
        return Results.Ok(new { deleted = true });
    }

    // профиль и прогресс; progress — тот же ProgressData, что приложение хранит у себя
    static async Task<IResult> Get(ClaimsPrincipal me, NpgsqlDataSource db)
    {
        await using var cmd = db.CreateCommand("""
            select u.id, u.login, u.display_name, u.role,
                   (p.data || case when p.lesson_progress_version = 0 then '{}'::jsonb
                       else jsonb_build_object('LessonProgressVersion', p.lesson_progress_version) end)::text, p.updated_at
            from psypath.users u join psypath.progress p on p.user_id = u.id
            where u.id = $1
            """);
        cmd.Parameters.AddWithValue(me.UserId());
        await using var r = await cmd.ExecuteReaderAsync();
        if (!await r.ReadAsync()) return Errors.NotFound("Пользователь не найден");

        var user = new UserDto(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3));
        using var data = JsonDocument.Parse(r.GetString(4));
        return Results.Ok(new { user, progress = data.RootElement.Clone(), updatedAt = r.GetDateTime(5) });
    }

    static async Task<IResult> GetIslandAccess(ClaimsPrincipal me, NpgsqlDataSource db, CancellationToken cancel)
    {
        await using var cmd = db.CreateCommand("""
            select coalesce((data->>'AdminIslandAccessVersion')::bigint, 0),
                   coalesce(data->'AdminIslandAccess', '{}'::jsonb)::text, lesson_progress_version
            from psypath.progress where user_id = $1
            """);
        cmd.Parameters.AddWithValue(me.UserId());
        await using var reader = await cmd.ExecuteReaderAsync(cancel);
        if (!await reader.ReadAsync(cancel)) return Errors.NotFound("Профиль не найден");
        using var access = JsonDocument.Parse(reader.GetString(1));
        return Results.Ok(new { version = reader.GetInt64(0), access = access.RootElement.Clone(), lessonProgressVersion = reader.GetInt64(2) });
    }

    // приложение присылает ProgressData целиком; числа для статистики достаём отсюда же
    static async Task<IResult> PutProgress(JsonElement body, ClaimsPrincipal me, NpgsqlDataSource db)
    {
        if (body.ValueKind != JsonValueKind.Object) return Errors.Bad("Ожидался объект прогресса");
        if (body.GetRawText().Length > 200_000) return Errors.Bad("Слишком большой прогресс");
        // Старый APK получает версию прогресса в токене после повторного входа.
        long lessonProgressVersion = me.LessonProgressVersion();
        if (Prop(body, "LessonProgressVersion") is { } version &&
            (version.ValueKind != JsonValueKind.Number || !version.TryGetInt64(out lessonProgressVersion)))
            return Errors.Bad("Неверная версия прогресса");

        DateOnly? lastActive = DateOnly.TryParseExact(Str(body, "LastActive"), "yyyy-MM-dd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

        await using var cmd = db.CreateCommand("""
            update psypath.progress
            set rating = case when data->>'AdminRevision' is distinct from $8->>'AdminRevision' then rating else $2 end,
                total_xp = case when data->>'AdminRevision' is distinct from $8->>'AdminRevision' then total_xp else $3 end,
                streak = $4, last_active = $5, answered = $6, correct = $7,
                data = (case when data->>'AdminRevision' is distinct from $8->>'AdminRevision'
                    then $8 || jsonb_build_object('Rating',rating,'TotalXp',total_xp,'AdminRevision',data->>'AdminRevision')
                    else $8 end)
                    - array(select key from jsonb_object_keys($8) as incoming(key)
                            where lower(key) in ('adminislandaccess', 'adminislandaccessversion', 'lessonprogressversion'))
                    || jsonb_strip_nulls(jsonb_build_object('AdminIslandAccess', data->'AdminIslandAccess',
                        'AdminIslandAccessVersion', data->'AdminIslandAccessVersion')),
                updated_at = clock_timestamp()
            where user_id = $1 and lesson_progress_version = $9 returning rating,total_xp,data->>'AdminRevision'
            """);
        cmd.Parameters.AddWithValue(me.UserId());
        cmd.Parameters.AddWithValue(Math.Clamp(Num(body, "Rating", 100), 0, 1000));
        cmd.Parameters.AddWithValue((int)Num(body, "TotalXp"));
        cmd.Parameters.AddWithValue((int)Num(body, "Streak"));
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)lastActive ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
        cmd.Parameters.AddWithValue((int)Num(body, "Answered"));
        cmd.Parameters.AddWithValue((int)Num(body, "Correct"));
        cmd.Parameters.Add(new NpgsqlParameter { Value = body.GetRawText(), NpgsqlDbType = NpgsqlDbType.Jsonb });
        cmd.Parameters.AddWithValue(lessonProgressVersion);
        await using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return LessonProgressChanged();
        return Results.Ok(new { saved = true, rating = reader.GetDouble(0), totalXp = reader.GetInt32(1), adminRevision = reader.IsDBNull(2) ? null : reader.GetString(2) });
    }

    static async Task<IResult> PostLesson(LessonResultRequest req, ClaimsPrincipal me, NpgsqlDataSource db)
    {
        if (string.IsNullOrWhiteSpace(req.LessonId) || req.LessonId.Length > 64) return Errors.Bad("Неверный lessonId");
        if (req.Accuracy is < 0 or > 100) return Errors.Bad("accuracy от 0 до 100");

        await using var cmd = db.CreateCommand("""
            insert into psypath.lesson_results (user_id, lesson_id, accuracy, mistakes, xp)
            select user_id, $2, $3, $4, $5
            from psypath.progress where user_id = $1 and lesson_progress_version = $6 for share
            """);
        cmd.Parameters.AddWithValue(me.UserId());
        cmd.Parameters.AddWithValue(req.LessonId);
        cmd.Parameters.AddWithValue(req.Accuracy);
        cmd.Parameters.AddWithValue(Math.Max(0, req.Mistakes));
        cmd.Parameters.AddWithValue(Math.Max(0, req.Xp));
        cmd.Parameters.AddWithValue(req.LessonProgressVersion ?? me.LessonProgressVersion());
        if (await cmd.ExecuteNonQueryAsync() != 1) return LessonProgressChanged();
        return Results.Ok(new { saved = true });
    }

    static IResult LessonProgressChanged() => Errors.Conflict("Прогресс уроков обновился. Загрузите его с сервера.");

    static async Task<IResult> PostQuestionnaire(QuestionnaireResultRequest req, ClaimsPrincipal me, NpgsqlDataSource db)
    {
        if (string.IsNullOrWhiteSpace(req.QuestionnaireId) || req.QuestionnaireId.Length > 64) return Errors.Bad("Неверный questionnaireId");
        if (req.Scores.ValueKind != JsonValueKind.Array) return Errors.Bad("scores должен быть массивом");

        await using var cmd = db.CreateCommand(
            "insert into psypath.questionnaire_results (user_id, questionnaire_id, headline, scores) values ($1, $2, $3, $4)");
        cmd.Parameters.AddWithValue(me.UserId());
        cmd.Parameters.AddWithValue(req.QuestionnaireId);
        cmd.Parameters.AddWithValue((req.Headline ?? "").Trim());
        cmd.Parameters.Add(new NpgsqlParameter { Value = req.Scores.GetRawText(), NpgsqlDbType = NpgsqlDbType.Jsonb });
        await cmd.ExecuteNonQueryAsync();
        return Results.Ok(new { saved = true });
    }

    // топ-10 по XP и своё место; админы, заблокированные, скрывшие себя и новички с 0 XP не участвуют.
    // Аватарка — поле Avatar из прогресса, который приложение присылает целиком; миграция базы не нужна.
    // Рамка аватарки (1.6.4) — поле Frame оттуда же
    static async Task<IResult> Top(ClaimsPrincipal me, NpgsqlDataSource db)
    {
        long id = me.UserId();
        bool hidden;
        await using (var cmd = db.CreateCommand("select hide_in_top from psypath.users where id = $1"))
        {
            cmd.Parameters.AddWithValue(id);
            if (await cmd.ExecuteScalarAsync() is not bool h) return Errors.NotFound("Пользователь не найден");
            hidden = h;
        }

        await using var list = db.CreateCommand("""
            with ranked as (
                select u.id, u.display_name, p.total_xp, coalesce(p.data->>'Avatar', '') as avatar,
                       coalesce(p.data->>'Frame', '') as frame,
                       row_number() over (order by p.total_xp desc, u.id) as place
                from psypath.users u join psypath.progress p on p.user_id = u.id
                where u.role = 'user' and not u.is_blocked and not u.hide_in_top and p.total_xp > 0
            )
            select id, display_name, total_xp, place, avatar, frame from ranked
            where place <= 10 or id = $1
            order by place
            """);
        list.Parameters.AddWithValue(id);

        var top = new List<object>();
        long? place = null;
        await using var r = await list.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            bool isMe = r.GetInt64(0) == id;
            long p = r.GetInt64(3);
            if (isMe) place = p;
            if (p <= 10) top.Add(new { place = p, name = r.GetString(1), xp = r.GetInt32(2), me = isMe, avatar = r.GetString(4), frame = r.GetString(5) });
        }
        return Results.Ok(new { top, place, hidden });
    }

    static async Task<IResult> PutTop(TopRequest req, ClaimsPrincipal me, NpgsqlDataSource db)
    {
        await using var cmd = db.CreateCommand("update psypath.users set hide_in_top = $2 where id = $1");
        cmd.Parameters.AddWithValue(me.UserId());
        cmd.Parameters.AddWithValue(req.Hidden);
        await cmd.ExecuteNonQueryAsync();
        return Results.Ok(new { saved = true });
    }

    static JsonElement? Prop(JsonElement obj, string name)
    {
        foreach (var p in obj.EnumerateObject())
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p.Value;
        return null;
    }

    static double Num(JsonElement obj, string name, double fallback = 0) =>
        Prop(obj, name) is { ValueKind: JsonValueKind.Number } v ? v.GetDouble() : fallback;

    static string Str(JsonElement obj, string name) =>
        Prop(obj, name) is { ValueKind: JsonValueKind.String } v ? v.GetString()! : "";
}
