namespace EPM_Dashboard.Server.Domain;

/// <summary>One login or logout event read from an Oracle EPM environment.</summary>
public sealed record UserActivity(
    string Environment,
    string UserName,
    string Action,
    DateTimeOffset? Timestamp,
    string? IpAddress,
    string? Details);

public sealed record EnvironmentActivityStatus(string Environment, bool Reachable, string? Error, int Count);

public sealed record UserActivitySnapshot(
    IReadOnlyList<UserActivity> Items,
    IReadOnlyList<EnvironmentActivityStatus> Environments);
