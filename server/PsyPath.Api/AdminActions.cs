using System.Security.Claims;
using Npgsql;

namespace PsyPath.Api;

public record MetricEdit(Guid Operation, DateTime Revision, double? Rating, int? TotalXp);
public record StaffMessage(string Login, string Text);
public record UserMessage(string? Text);
public record IslandAccessEdit(bool? Open);

public static class AdminActions
{
    public static async Task<IResult> SetIslandAccess(long id, int island, IslandAccessEdit edit,
        NpgsqlDataSource db, CancellationToken cancel)
    {
        if (island is < 2 or > 4 || edit.Open is not bool open)
            return Errors.Bad("Укажи остров 2–4 и статус доступа");
        await using var cmd = db.CreateCommand("""
            update psypath.progress
            set data = data || jsonb_build_object(
                'AdminIslandAccess', coalesce(data->'AdminIslandAccess', '{}'::jsonb) || jsonb_build_object($2::text, $3::boolean),
                'AdminIslandAccessVersion', coalesce((data->>'AdminIslandAccessVersion')::bigint, 0) + 1)
            where user_id = $1
            """);
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(island.ToString(System.Globalization.CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue(open);
        return await cmd.ExecuteNonQueryAsync(cancel) == 1
            ? Results.NoContent()
            : Errors.NotFound("Пользователь не найден");
    }

    public static Task<IResult> DeleteAccount(long id, ClaimsPrincipal me, NpgsqlDataSource db, CancellationToken cancel) =>
        MeEndpoints.RemoveAccount(id, me.UserId(), db, cancel);

    public static async Task<IResult> MessageUser(long id, UserMessage message, NpgsqlDataSource db, CancellationToken cancel)
    {
        string? text = message.Text?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 2000)
            return Errors.Bad("Укажи сообщение до 2000 символов");
        await using var cmd = db.CreateCommand("""
            insert into psypath.inbox(recipient,message) select id,$2 from psypath.users where id=$1
            """);
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(text);
        return await cmd.ExecuteNonQueryAsync(cancel) == 1
            ? Results.NoContent()
            : Errors.NotFound("Получатель не найден");
    }

    public static async Task<IResult> Edit(long id, MetricEdit edit, ClaimsPrincipal me, NpgsqlDataSource db)
    {
        if (edit.Operation == Guid.Empty || edit.Revision.Kind != DateTimeKind.Utc ||
            edit.Rating is null or < 0 or > 1000 || edit.TotalXp is null or < 0)
            return Errors.Bad("Проверь рейтинг (0–1000) и количество XP");
        await using var conn = await db.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using var receipt = new NpgsqlCommand("""
            insert into psypath.admin_edits(actor,operation) values ($1,$2) on conflict do nothing
            """, conn, tx);
        receipt.Parameters.AddWithValue(me.UserId());
        receipt.Parameters.AddWithValue(edit.Operation);
        if (await receipt.ExecuteNonQueryAsync() == 0) return Results.Ok(new { saved = true });
        await using var update = new NpgsqlCommand("""
            update psypath.progress set rating=$2, total_xp=$3, updated_at=clock_timestamp(),
              data=data || jsonb_build_object('Rating',$2,'TotalXp',$3,'AdminRevision',$5::text)
            where user_id=$1 and updated_at=$4
            """, conn, tx);
        update.Parameters.AddWithValue(id);
        update.Parameters.AddWithValue(edit.Rating.Value);
        update.Parameters.AddWithValue(edit.TotalXp.Value);
        update.Parameters.AddWithValue(edit.Revision);
        update.Parameters.AddWithValue(edit.Operation.ToString());
        if (await update.ExecuteNonQueryAsync() != 1)
            return Errors.Conflict("Показатели изменились. Проверь текущие значения и прими решение.");
        await tx.CommitAsync();
        return Results.Ok(new { saved = true });
    }

    public static async Task<IResult> Message(StaffMessage msg, NpgsqlDataSource db)
    {
        if (string.IsNullOrWhiteSpace(msg.Login) || string.IsNullOrWhiteSpace(msg.Text) || msg.Text.Length > 2000)
            return Errors.Bad("Укажи логин и сообщение до 2000 символов");
        await using var cmd = db.CreateCommand("""
            insert into psypath.inbox(recipient,message) select id,$2 from psypath.users where lower(login)=lower($1)
            """);
        cmd.Parameters.AddWithValue(msg.Login.Trim());
        cmd.Parameters.AddWithValue(msg.Text.Trim());
        return await cmd.ExecuteNonQueryAsync() == 1 ? Results.Ok() : Errors.NotFound("Получатель не найден");
    }

    public static async Task<IResult> Inbox(ClaimsPrincipal me, NpgsqlDataSource db)
    {
        await using var cmd = db.CreateCommand("select id,message from psypath.inbox where recipient=$1 order by id limit 25");
        cmd.Parameters.AddWithValue(me.UserId());
        await using var r = await cmd.ExecuteReaderAsync();
        var items = new List<object>();
        while (await r.ReadAsync()) items.Add(new { id = r.GetInt64(0), text = r.GetString(1) });
        return Results.Ok(items);
    }

    public static async Task<IResult> Acknowledge(long id, ClaimsPrincipal me, NpgsqlDataSource db)
    {
        await using var cmd = db.CreateCommand("delete from psypath.inbox where recipient=$1 and id=$2");
        cmd.Parameters.AddWithValue(me.UserId());
        cmd.Parameters.AddWithValue(id);
        return await cmd.ExecuteNonQueryAsync() == 1 ? Results.NoContent() : Results.NotFound();
    }
}
