namespace EPM_Dashboard.Server.Epm;

public sealed class EpmOptions
{
    public const string SectionName = "Epm";

    /// <summary>How long the API caches the job list it reads from SQL Server.</summary>
    public int CacheSeconds { get; set; } = 30;

    /// <summary>Default credentials (identityDomain.username) used for every environment read from dbo.Environment.</summary>
    public string Username { get; set; } = "";

    public string Password { get; set; } = "";

    /// <summary>
    /// Optional per-environment overrides, matched by Name to dbo.Environment rows (credentials, applications, API version).
    /// An entry with no matching row is used as-is.
    /// </summary>
    public List<EpmEnvironmentOptions> Environments { get; set; } = [];
}

public sealed class EpmEnvironmentOptions
{
    public string Name { get; set; } = "";

    /// <summary>e.g. https://mypod.oraclecloud.com</summary>
    public string BaseUrl { get; set; } = "";

    public string ApiVersion { get; set; } = "v3";

    /// <summary>Format: identityDomain.username. Keep in user-secrets, not appsettings.json.</summary>
    public string Username { get; set; } = "";

    public string Password { get; set; } = "";

    /// <summary>Applications to read. Empty = discover through GET /applications.</summary>
    public List<string> Applications { get; set; } = [];
}
