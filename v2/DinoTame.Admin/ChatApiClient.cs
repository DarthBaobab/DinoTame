using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using DinoTame.Core;

namespace DinoTame.Admin;

public sealed class ChatApiException(HttpStatusCode statusCode, string message) : Exception(message)
{
    public HttpStatusCode StatusCode { get; } = statusCode;
}

public sealed class ChatApiClient(HttpClient client) : IDisposable
{
    public bool IsConfigured => client.DefaultRequestHeaders.Authorization != null;
    public static ChatApiClient CreateLocal(int timeoutSeconds = 5)
    {
        var client = AdminConnection.Create(timeoutSeconds);
        return new(client);
    }

    public Task<LoginView> LoginAsync(LoginRequest input, CancellationToken token) =>
        Exchange<LoginView>(new(HttpMethod.Post, "chat/oauth") { Content = JsonContent.Create(input) }, token);

    public Task<DashboardView> DashboardAsync(CancellationToken token) =>
        Exchange<DashboardView>(new(HttpMethod.Get, "dashboard"), token);

    public Task<BackupStatus> BackupsAsync(bool create, CancellationToken token) =>
        Exchange<BackupStatus>(new(create ? HttpMethod.Post : HttpMethod.Get, "backups"), token);

    public Task<EventPage> EventsAsync(string query, string category, long? before, CancellationToken token) =>
        Exchange<EventPage>(new(HttpMethod.Get, $"events?q={Uri.EscapeDataString(query)}&category={Uri.EscapeDataString(category)}"
            + (before == null ? "" : $"&before={before}")), token);

    public async Task<SettingsBundle> ReadBundleAsync(CancellationToken token)
    {
        var result = await Exchange<SettingsBundle>(new(HttpMethod.Get, "settings/bundle"), token);
        result.Validate();
        return result;
    }

    public async Task<SettingsBundle> ApplyBundleAsync(SettingsBundle input, CancellationToken token)
    {
        input.Validate();
        var saved = await Exchange<SettingsBundle>(new(HttpMethod.Put, "settings/bundle")
            { Content = JsonContent.Create(input) }, token);
        saved.Validate();
        if (saved.Game.Revision != input.Game.Revision + 1 || saved.Chat.Revision != input.Chat.Revision + 1 ||
            saved.Game.Rules != input.Game.Rules || saved.Chat.Rules.ChannelId != input.Chat.Rules.ChannelId ||
            JsonSerializer.Serialize(saved.Chat.Rules) != JsonSerializer.Serialize(input.Chat.Rules))
            throw new InvalidDataException("Speicherung nicht bestätigt. Bitte neu laden.");
        return saved;
    }

    public Task<EventReply> EventAsync(EventRequest input, CancellationToken token) =>
        Exchange<EventReply>(new(HttpMethod.Post, "dashboard/events") { Content = JsonContent.Create(input) }, token);

    public async Task<ChatSettingsSnapshot> ReadAsync(CancellationToken token)
    {
        var snapshot = await Exchange<ChatSettingsSnapshot>(new(HttpMethod.Get, "chat/settings"), token);
        Validate(snapshot);
        return snapshot;
    }

    public async Task<ChatConnectionStatus> ReadConnectionAsync(CancellationToken token)
    {
        var result = await Exchange<ChatConnectionStatus>(new(HttpMethod.Get, "chat/connection"), token);
        if (result.State is not ("disabled" or "configuration-required" or "waiting-for-channel" or "another-processor"
            or "connecting" or "connected" or "login-required" or "retrying" or "stopped") || (!result.Enabled && result.State != "disabled"))
            throw new InvalidDataException("Ungültiger Twitch-Verbindungsstatus.");
        return result;
    }

    public async Task<ChatSettingsSnapshot> SaveAsync(ChatSettingsSnapshot input, CancellationToken token)
    {
        Validate(input);
        if (input.Revision == long.MaxValue) throw new ArgumentOutOfRangeException(nameof(input));
        var snapshot = await Exchange<ChatSettingsSnapshot>(new(HttpMethod.Put, "chat/settings") { Content = JsonContent.Create(input) }, token);
        Validate(snapshot);
        if (snapshot.Revision != input.Revision + 1 || snapshot.Rules.ChannelId != input.Rules.ChannelId
            || snapshot.Rules.ArenaCost != input.Rules.ArenaCost || snapshot.Rules.ArenaSeconds != input.Rules.ArenaSeconds
            || snapshot.Rules.ArenaPause != input.Rules.ArenaPause || snapshot.Rules.ArenaWin != input.Rules.ArenaWin
            || snapshot.Rules.BossChance != input.Rules.BossChance || snapshot.Rules.MiniXp != input.Rules.MiniXp
            || snapshot.Rules.GammaXp != input.Rules.GammaXp || snapshot.Rules.BetaXp != input.Rules.BetaXp || snapshot.Rules.AlphaXp != input.Rules.AlphaXp
            || snapshot.Rules.LegendaryXp != input.Rules.LegendaryXp
            || snapshot.Rules.ArenaBonus != input.Rules.ArenaBonus || snapshot.Rules.ArenaLoss != input.Rules.ArenaLoss
            || snapshot.Rules.CritPercent != input.Rules.CritPercent || snapshot.Rules.CritMultiplier != input.Rules.CritMultiplier
            || snapshot.Rules.WinXp != input.Rules.WinXp || snapshot.Rules.LossXp != input.Rules.LossXp
            || snapshot.Rules.ManualTaming != input.Rules.ManualTaming
            || snapshot.Rules.HuntCost != input.Rules.HuntCost || snapshot.Rules.HpPerMeat != input.Rules.HpPerMeat
            || snapshot.Rules.Abilities.Any(a => !input.Rules.Abilities.Contains(a))
            || snapshot.Rules.Commands.Any(c => c != input.Rules.Commands.Single(b => b.Command == c.Command)))
            throw new InvalidDataException("Der gespeicherte Stand passt nicht zur Anfrage.");
        return snapshot;
    }

    public async Task<ChatPreviewResult> PreviewAsync(ChatPreviewRequest input, CancellationToken token)
    {
        input.Rules.Validate();
        input.Message.Validate();
        var result = await Exchange<ChatPreviewResult>(new(HttpMethod.Post, "chat/preview") { Content = JsonContent.Create(input) }, token);
        if (result.Status is not ("applied" or "replied" or "denied" or "invalid" or "disabled" or "unknown" or "ignored")
            || result.WouldChangePlayer != (result.Status == "applied"))
            throw new InvalidDataException("Ungültige Vorschau-Antwort.");
        return result;
    }

    private static void Validate(ChatSettingsSnapshot input)
    {
        if (input.Revision < 1 || input.Rules == null) throw new InvalidDataException("Ungültiger Einstellungsstand.");
        input.Rules.Validate();
    }

    private async Task<T> Exchange<T>(HttpRequestMessage request, CancellationToken token)
    {
        using (request)
        {
            if (!IsConfigured) throw new InvalidOperationException("Bitte im Hauptfenster unter „Einstellungen“ die Serververbindung prüfen.");
            using var response = await client.SendAsync(request, token);
            if (!response.IsSuccessStatusCode)
            {
                string? detail = null;
                try { detail = (await response.Content.ReadFromJsonAsync<ApiProblem>(token))?.Detail; }
                catch (JsonException) { }
                throw new ChatApiException(response.StatusCode, detail ?? "Die Anfrage konnte nicht abgeschlossen werden.");
            }
            return await response.Content.ReadFromJsonAsync<T>(token)
                ?? throw new InvalidDataException("Der Server hat keine Daten geliefert.");
        }
    }

    private sealed record ApiProblem(string? Detail);
    public void Dispose() => client.Dispose();
}
