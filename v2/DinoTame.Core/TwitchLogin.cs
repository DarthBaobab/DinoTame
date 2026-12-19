namespace DinoTame.Core;

public sealed record LoginRequest(string Action, string ClientId = "", Guid Attempt = default);
public sealed record LoginView(string State, string ClientId = "", string UserId = "",
    Guid Attempt = default, string Code = "", int Interval = 5);
