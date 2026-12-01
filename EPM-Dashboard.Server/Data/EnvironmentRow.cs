namespace EPM_Dashboard.Server.Data;

/// <summary>Read-only mapping of the existing dbo.Environment table in the Oracle-EPM database.</summary>
public class EnvironmentRow
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? EnvUrl { get; set; }
}
