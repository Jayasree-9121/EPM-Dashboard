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
    /// Path (relative to the environment URL) of Oracle's User Login Report REST API (all users, pod-wide).
    /// </summary>
    public string ActivityPath { get; set; } = "/interop/rest/security/v1/report/userloginreport";

    /// <summary>
    /// Optional per-environment overrides, matched by Name to dbo.Environment rows (credentials, applications, API version).
    /// An entry with no matching row is used as-is.
    /// </summary>
    public List<EpmEnvironmentOptions> Environments { get; set; } = [];
}

public sealed class EpmEnvironmentOptions
{
    public string ApplicationName { get; set; } = "";

    /// <summary>e.g. https://mypod.oraclecloud.com</summary>
    public string URL { get; set; } = "";

    public string ApiVersion { get; set; } = "v3";

    /// <summary>Format: identityDomain.username. Keep in user-secrets, not appsettings.json.</summary>
    public string Username { get; set; } = "";

    public string Password { get; set; } = "";
}
