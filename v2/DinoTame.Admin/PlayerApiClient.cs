using System.Net;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using DinoTame.Core;

namespace DinoTame.Admin;

public sealed class PlayerApiException(HttpStatusCode statusCode, string message) : Exception(message)
{
    public HttpStatusCode StatusCode { get; } = statusCode;
}

public sealed class PlayerApiClient(HttpClient client) : IDisposable
{
    public const int PageSize = 50;
    public bool IsConfigured => client.DefaultRequestHeaders.Authorization != null;

    public static PlayerApiClient CreateLocal()
    {
        var client = AdminConnection.Create();
        return new PlayerApiClient(client);
    }

    public async Task<PlayerSearchResult> SearchAsync(string query, int offset, CancellationToken token)
    {
        var result = await Exchange<PlayerSearchResult>(new HttpRequestMessage(HttpMethod.Get,
            $"players?q={Uri.EscapeDataString(query)}&offset={offset}&limit={PageSize}"), token);
        if (result.Items == null || result.Items.Count > PageSize || result.Offset != offset || result.Limit != PageSize)
            throw new InvalidDataException("Ungültige Trefferliste.");
        foreach (var item in result.Items)
        {
            if (item?.Player == null || item.Revision < 1 || item.DinoCount < 0)
                throw new InvalidDataException("Ungültiger Spieler in der Trefferliste.");
            item.Player.Validate();
        }
        return result;
    }

    public async Task<PlayerSnapshot> CreateAsync(CreatePlayerRequest input, CancellationToken token)
    {
        var player = new Player(input.TwitchUserId, input.Login, input.DisplayName, Player.StartingPaste);
        player.Validate();
        var result = await Exchange<PlayerSnapshot>(new(HttpMethod.Post, "players")
        {
            Content = JsonContent.Create(input)
        }, token);
        result.Validate();
        if (result.Player != player || result.Revision != 1 || result.Dinos.Count != 0)
            throw new InvalidDataException("Unerwarteter Startbestand.");
        return result;
    }

    public async Task<PlayerSnapshot> ReadAsync(string twitchUserId, CancellationToken token)
    {
        Player.ValidateId(twitchUserId);
        var snapshot = await Exchange<PlayerSnapshot>(new HttpRequestMessage(HttpMethod.Get, "players/" + twitchUserId), token);
        snapshot.Validate();
        if (snapshot.Player.TwitchUserId != twitchUserId) throw new InvalidDataException("Falscher Spielerstand.");
        return snapshot;
    }

    public async Task<PlayerSnapshot> SaveAsync(string twitchUserId, UpdatePlayerRequest changes, CancellationToken token)
    {
        Player.ValidateId(twitchUserId);
        var snapshot = await Exchange<PlayerSnapshot>(new HttpRequestMessage(HttpMethod.Put, "players/" + twitchUserId)
        {
            Content = JsonContent.Create(changes)
        }, token);
        snapshot.Validate();
        if (snapshot.Player.TwitchUserId != twitchUserId || snapshot.Revision != changes.Revision + 1)
            throw new InvalidDataException("Der gespeicherte Spielerstand passt nicht zur Anfrage.");
        return snapshot;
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
                throw new PlayerApiException(response.StatusCode, detail ?? "Die Anfrage konnte nicht abgeschlossen werden.");
            }
            return await response.Content.ReadFromJsonAsync<T>(token)
                ?? throw new InvalidDataException("Der Server hat keine Daten geliefert.");
        }
    }

    private sealed record ApiProblem(string? Detail);
    public void Dispose() => client.Dispose();
}
