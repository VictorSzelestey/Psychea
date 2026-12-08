using System.Text.Json;

namespace PsyPath.Services;

public record PendingEdit(Guid Operation, long Target, DateTime Revision, double Rating, int TotalXp, bool Conflict = false);
public record AdminSnapshot(string Key, DateTime Updated, string Json);

public static class AdminStore
{
    static readonly object Disk = new();
    static readonly SemaphoreSlim Sending = new(1, 1);
    static string Key(long id, string kind) => $"admin_{id}_{kind}";

    static List<T> Read<T>(long id, string kind)
    {
        try { return JsonSerializer.Deserialize<List<T>>(Preferences.Default.Get(Key(id, kind), "[]")) ?? new(); }
        catch (JsonException) { return new(); }
    }

    static void Write<T>(long id, string kind, List<T> rows) =>
        Preferences.Default.Set(Key(id, kind), JsonSerializer.Serialize(rows));

    public static void Forget(long id)
    {
        lock (Disk)
        {
            Preferences.Default.Remove(Key(id, "snapshot"));
            Preferences.Default.Remove(Key(id, "queue"));
        }
    }

    public static void DiscardDeletedAccount(long target)
    {
        lock (Disk)
        {
            long owner = Api.User?.Id ?? 0;
            if (!Allowed(owner)) return;
            var edits = Read<PendingEdit>(owner, "queue");
            edits.RemoveAll(edit => edit.Target == target);
            Write(owner, "queue", edits);
            var snapshots = Read<AdminSnapshot>(owner, "snapshot");
            snapshots.RemoveAll(snapshot => snapshot.Key == $"user/{target}" ||
                snapshot.Key == "summary" || snapshot.Key.StartsWith("page/"));
            Write(owner, "snapshot", snapshots);
        }
    }

    static bool Allowed(long id) => Api.LoggedIn && Api.User is { IsAdmin: true } user && user.Id == id;

    public static async Task<ApiResult> Fetch(string key, string path)
    {
        long id = Api.User?.Id ?? 0;
        if (!Allowed(id)) return new(false, 403, "Нет доступа");
        await Flush();
        if (!Allowed(id)) return new(false, 403, "Нет доступа");
        var result = await Api.Read(path);
        lock (Disk)
        {
            if (!Allowed(id)) return new(false, 403, "Нет доступа");
            if (result.Status is 401 or 403)
            {
                Forget(id);
                return result;
            }
            var rows = Read<AdminSnapshot>(id, "snapshot");
            if (result.Ok)
            {
                var body = result.Body;
                // Offline cards retain editable metrics only.
                string json = key.StartsWith("user/") ? JsonSerializer.Serialize(new
                {
                    user = body.GetProperty("user"), questionnaires = Array.Empty<object>(), lessons = Array.Empty<object>()
                }) : body.GetRawText();
                rows.RemoveAll(r => r.Key == key);
                if (json.Length <= 32000) rows.Insert(0, new(key, DateTime.UtcNow, json));
                while (rows.Count > 14 || rows.Sum(r => r.Json.Length) > 120000)
                    rows.RemoveAt(rows.FindLastIndex(r => r.Key != "summary" && r.Key != "page/0"));
                Write(id, "snapshot", rows);
                return result with { Error = "Онлайн" };
            }
            if (result.Status != 0 && result.Status < 500) return result;
            var saved = rows.Find(r => r.Key == key);
            if (saved == null && key.StartsWith("user/") && long.TryParse(key[5..], out long target))
            {
                foreach (var page in rows.Where(row => row.Key.StartsWith("page/")))
                {
                    using var document = JsonDocument.Parse(page.Json);
                    var user = document.RootElement.EnumerateArray().FirstOrDefault(u => u.GetProperty("id").GetInt64() == target);
                    if (user.ValueKind == JsonValueKind.Undefined) continue;
                    return new(true, 0, $"Офлайн-редактор · {page.Updated.ToLocalTime():dd.MM.yyyy HH:mm}",
                        JsonSerializer.SerializeToElement(new { user }));
                }
            }
            return saved == null ? new(false, 0, "Офлайн-редактор · сохранённых данных пока нет") :
                new(true, 0, $"Офлайн-редактор · {saved.Updated.ToLocalTime():dd.MM.yyyy HH:mm}", JsonSerializer.Deserialize<JsonElement>(saved.Json));
        }
    }

    public static PendingEdit? Pending(long target)
    {
        lock (Disk) return Api.User is { IsAdmin: true } u && Allowed(u.Id)
            ? Read<PendingEdit>(u.Id, "queue").Find(e => e.Target == target) : null;
    }

    public static void AcceptServer(long id, Guid operation)
    {
        lock (Disk)
        {
            if (!Allowed(id)) return;
            var rows = Read<PendingEdit>(id, "queue");
            rows.RemoveAll(e => e.Operation == operation && e.Conflict);
            Write(id, "queue", rows);
        }
    }

    public static bool Queue(long id, PendingEdit edit)
    {
        lock (Disk)
        {
            if (!Allowed(id)) return false;
            var rows = Read<PendingEdit>(id, "queue");
            if (rows.Any(e => e.Target == edit.Target && !e.Conflict)) return false;
            rows.RemoveAll(e => e.Target == edit.Target);
            if (rows.Count >= 100) return false;
            rows.Add(edit);
            Write(id, "queue", rows);
            return true;
        }
    }

    public static async Task Flush()
    {
        long id = Api.User?.Id ?? 0;
        if (!Allowed(id)) return;
        await Sending.WaitAsync();
        try
        {
            while (Allowed(id))
            {
                PendingEdit? edit;
                lock (Disk) edit = Read<PendingEdit>(id, "queue").Find(e => !e.Conflict);
                if (edit == null) return;
                var r = await Api.SendEdit(edit);
                lock (Disk)
                {
                    if (!Allowed(id)) return;
                    if (r.Status is 401 or 403) { Forget(id); return; }
                    if (!r.Ok && r.Status != 409) return;
                    var rows = Read<PendingEdit>(id, "queue");
                    int index = rows.FindIndex(e => e.Operation == edit.Operation);
                    if (index < 0) continue;
                    if (r.Ok) rows.RemoveAt(index);
                    else rows[index] = edit with { Conflict = true };
                    Write(id, "queue", rows);
                }
            }
        }
        finally { Sending.Release(); }
    }

    public static async Task Warm()
    {
        var owner = Api.User;
        if (owner?.IsAdmin != true) return;
        await Flush();
        if (owner != Api.User) return;
        await Task.WhenAll(Api.AdminSummary(), Api.AdminUsers(0));
    }
}
