using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using PsyPath.Models;

namespace PsyPath.Services;

public record ApiUser(long Id, string Login, string DisplayName, string Role)
{
    public bool IsAdmin => Role == "admin";
    public bool IsManager => Role == "manager";
    public bool CanEditContent => IsAdmin || IsManager;
    public string RoleCaption => Role switch { "admin" => "АДМИН", "manager" => "МЕНЕДЖЕР", _ => "" };
}

// ответ сервера: Status 0 — нет связи; Error — текст, который можно показать пользователю
public record ApiResult(bool Ok, int Status, string Error = "", JsonElement Body = default);

public static class Api
{
    // сервер в облаке НГТУ (публикация TCP 6354 → 5080); когда заработает домен,
    // лучше перейти на https://psypath.cloud.nstu.ru — там шифрование.
    // Для локального API в Debug передай PsyPathApiUrl при сборке, например http://10.0.2.2:5080.
    const string DefaultUrl = "http://217.71.129.139:6354";

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    static string? token;

    public static ApiUser? User { get; private set; }
    public static bool LoggedIn => token != null && User != null;

    public static string BaseUrl { get; } = typeof(Api).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(attribute => attribute.Key == "PsyPath.ApiUrl")?.Value?.TrimEnd('/') ?? DefaultUrl;

    static bool UsesHttps => Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;
    static readonly HttpClient HttpsOnly = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(10) };

    public static async Task RestoreSession()
    {
        try { token = await SecureStorage.Default.GetAsync("token"); }
        catch { token = null; }
        var json = Preferences.Default.Get("user", "");
        try { User = string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<ApiUser>(json, Web); }
        catch { User = null; }
        if (User == null) token = null;
    }

    public static void Logout()
    {
        token = null;
        User = null;
        SecureStorage.Default.Remove("token");
        Preferences.Default.Remove("user");
    }

    // роль или имя могли поменяться на сервере
    public static void UpdateUser(JsonElement user)
    {
        var updated = user.Deserialize<ApiUser>(Web);
        if (updated != User) AppState.AccountChanged();
        if (User is { IsAdmin: true } prior && (updated?.Id != prior.Id || !updated.IsAdmin)) AdminStore.Forget(prior.Id);
        User = updated;
        Preferences.Default.Set("user", JsonSerializer.Serialize(User, Web));
    }

    public static async Task<ApiResult> Login(string login, string password)
    {
        var r = await Send(HttpMethod.Post, "/api/auth/login", new { login, password });
        if (r.Ok) await SetSession(r.Body);
        return r;
    }

    public static async Task<ApiResult> Register(string login, string password, string displayName)
    {
        var r = await Send(HttpMethod.Post, "/api/auth/register", new { login, password, displayName });
        if (r.Ok) await SetSession(r.Body);
        return r;
    }

    static async Task SetSession(JsonElement body)
    {
        token = body.GetProperty("token").GetString();
        UpdateUser(body.GetProperty("user"));
        await SecureStorage.Default.SetAsync("token", token!);
        _ = AdminStore.Warm();
    }

    // новый токен вместо старого: пока приложение запускают, сессия не истекает
    public static async Task<ApiResult> RefreshSession()
    {
        var session = token;
        var r = await Send(HttpMethod.Post, "/api/auth/refresh");
        if (session != token) return new(false, 409, "Аккаунт изменился");
        if (r.Ok) await SetSession(r.Body);
        return r;
    }

    public static Task<ApiResult> Me() => Send(HttpMethod.Get, "/api/me");
    public static Task<ApiResult> IslandAccess() => Send(HttpMethod.Get, "/api/me/island-access");
    public static Task<ApiResult> Top() => Send(HttpMethod.Get, "/api/me/top");
    public static Task<ApiResult> SetTopHidden(bool hidden) => Send(HttpMethod.Put, "/api/me/top", new { hidden });
    public static Task<ApiResult> DeleteAccount(string password) => Send(HttpMethod.Post, "/api/me/delete", new { password });
    // промокод из магазина: сервер отмечает активацию и отвечает наградой { reward, amount, item }
    public static Task<ApiResult> RedeemPromo(string code) => Send(HttpMethod.Post, "/api/me/promo", new { code });

    // ProgressData уходит как есть, сервер сам берёт из него числа для статистики
    public static Task<ApiResult> PushProgress(ProgressData p) =>
        SendRaw(HttpMethod.Put, "/api/me/progress", JsonSerializer.Serialize(p));

    // результаты уроков и опросников уходят через очередь Sync: тело собрано заранее
    public static Task<ApiResult> PostJson(string path, string json) => SendRaw(HttpMethod.Post, path, json);

    public static Task<ApiResult> ContentVersions() => Send(HttpMethod.Get, "/api/content/versions");
    public static Task<ApiResult> Content(string name) => Send(HttpMethod.Get, $"/api/content/{name}");

    public static Task<ApiResult> AdminStats() => Send(HttpMethod.Get, "/api/admin/stats");
    internal static Task<ApiResult> Read(string path) => Send(HttpMethod.Get, path);
    public static Task<ApiResult> AdminSummary() => AdminStore.Fetch("summary", "/api/admin/summary");
    public static Task<ApiResult> AdminUsers(int page) => AdminStore.Fetch($"page/{page}", $"/api/admin/users?page={page}");
    public static Task<ApiResult> AdminUser(long id) => AdminStore.Fetch($"user/{id}", $"/api/admin/users/{id}");
    internal static Task<ApiResult> SendEdit(PendingEdit edit) =>
        Send(HttpMethod.Put, $"/api/admin/users/{edit.Target}/metrics", edit);
    public static Task<ApiResult> MessageUser(long id, string text) =>
        Send(HttpMethod.Post, $"/api/admin/users/{id}/messages", new { text });
    public static Task<ApiResult> SetIslandAccess(long id, int island, bool open) =>
        Send(HttpMethod.Put, $"/api/admin/users/{id}/islands/{island}", new { open });
    public static Task<ApiResult> AdminDeleteAccount(long id) =>
        Send(HttpMethod.Delete, $"/api/admin/users/{id}");
    public static Task<ApiResult> IssuePasswordReset(long id) =>
        SendRecovery($"/api/admin/users/{id}/password-reset");
    public static Task<ApiResult> ResetPassword(string login, string code, string password) =>
        SendRecovery("/api/auth/reset-password", new { login, code, password });

    static Task<ApiResult> SendRecovery(string path, object? body = null) =>
        UsesHttps
            ? SendRaw(HttpMethod.Post, path, body == null ? null : JsonSerializer.Serialize(body, Web), HttpsOnly)
            : Task.FromResult(new ApiResult(false, 0, "Восстановление пароля доступно только через HTTPS."));
    public static Task<ApiResult> Inbox() => Read("/api/me/inbox");
    public static Task<ApiResult> Acknowledge(long id) => Send(HttpMethod.Delete, $"/api/me/inbox/{id}");
    // role: user, manager или admin; снять роль администратора сервер не даст
    public static Task<ApiResult> SetRole(long id, string role) =>
        Send(HttpMethod.Put, $"/api/admin/users/{id}/role", new { role });
    public static Task<ApiResult> AdminPromos() => Send(HttpMethod.Get, "/api/admin/promo");
    // reward: crystals (amount) или item (id предмета магазина); maxUses null — без ограничения
    public static Task<ApiResult> CreatePromo(string code, string reward, int amount, string item, int? maxUses) =>
        Send(HttpMethod.Post, "/api/admin/promo", new { code, reward, amount, item, maxUses });
    public static Task<ApiResult> DeletePromo(string code) => Send(HttpMethod.Delete, $"/api/admin/promo/{Uri.EscapeDataString(code)}");
    public static Task<ApiResult> ContentHistory(string name) => Send(HttpMethod.Get, $"/api/admin/content/{name}/history");
    public static Task<ApiResult> Rollback(string name, int version) =>
        Send(HttpMethod.Post, $"/api/admin/content/{name}/rollback/{version}");

    // version — версия, которую админ открыл для правки
    public static Task<ApiResult> SaveContent(string name, int version, string dataJson) =>
        SendRaw(HttpMethod.Put, $"/api/admin/content/{name}", $"{{\"version\":{version},\"data\":{dataJson}}}");

    static Task<ApiResult> Send(HttpMethod method, string path, object? body = null) =>
        SendRaw(method, path, body == null ? null : JsonSerializer.Serialize(body, Web));

    static async Task<ApiResult> SendRaw(HttpMethod method, string path, string? json, HttpClient? client = null)
    {
        try
        {
            using var req = new HttpRequestMessage(method, BaseUrl + path);
            if (json != null) req.Content = new StringContent(json, Encoding.UTF8, "application/json");
            if (token != null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            using var resp = await (client ?? Http).SendAsync(req);
            var text = await resp.Content.ReadAsStringAsync();
            JsonElement body = default;
            if (text.Length > 0 && (resp.IsSuccessStatusCode || resp.Content.Headers.ContentType?.MediaType?.Contains("json") == true))
            {
                using var doc = JsonDocument.Parse(text);
                body = doc.RootElement.Clone();
            }

            int status = (int)resp.StatusCode;
            if (!resp.IsSuccessStatusCode) CrashLog.Write("API", $"{method} {path}: HTTP {status}");
            if (resp.IsSuccessStatusCode) return new ApiResult(true, status, Body: body);

            string error = resp.StatusCode switch
            {
                HttpStatusCode.TooManyRequests => "Слишком много попыток, подожди минуту",
                _ when body.ValueKind == JsonValueKind.Object && body.TryGetProperty("error", out var e) => e.GetString() ?? "",
                HttpStatusCode.Unauthorized => "Сессия истекла, войди заново",
                HttpStatusCode.Forbidden => "Нет доступа",
                _ => $"Ошибка сервера ({status})"
            };
            return new ApiResult(false, status, error);
        }
        // AndroidMessageHandler может отдать WebException напрямую (Socket closed),
        // без оболочки HttpRequestException. Ошибки чтения и отмена тоже оставляют
        // прогресс в офлайн-очереди вместо исключения из фоновой синхронизации.
        catch (Exception ex) when (ex is HttpRequestException or WebException or IOException
            or System.Net.Sockets.SocketException or OperationCanceledException or JsonException or UriFormatException)
        {
            CrashLog.Write("API", ex, $"{method} {path}");
            return new ApiResult(false, 0, "Нет связи с сервером");
        }
    }
}
