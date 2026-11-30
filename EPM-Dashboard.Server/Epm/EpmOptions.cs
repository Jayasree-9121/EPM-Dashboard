namespace EPM_Dashboard.Server.Epm;

public sealed class EpmOptions
{
    public const string SectionName = "Epm";

    /// <summary>When true, the dashboard serves generated sample data instead of calling Oracle.</summary>
    public bool UseMock { get; set; } = true;

    /// <summary>How long a fetched snapshot is cached, to protect Oracle rate limits.</summary>
    public int CacheSeconds { get; set; } = 30;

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

    /// <summary>Max jobs fetched per application per refresh.</summary>
    public int MaxJobsPerApplication { get; set; } = 200;
}
