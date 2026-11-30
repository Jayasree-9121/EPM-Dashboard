using EPM_Dashboard.Server.Domain;

namespace EPM_Dashboard.Server.Epm;

/// <summary>Generates realistic sample jobs so the UI can be built without Oracle credentials.</summary>
public sealed class MockEpmClient : IEpmClient
{
    private static readonly (string Env, string App)[] Targets =
    [
        ("Prod", "Planning"), ("Prod", "FCCS"), ("Prod", "Tax Reporting"),
        ("Test", "Planning"), ("Dev", "Planning"), ("Dev", "FCCS")
    ];

    private static readonly (string Name, string Type, string? Error)[] Definitions =
    [
        ("Nightly Consolidation", "Rules", "Consolidation failed: missing FX rate for period Nov-26"),
        ("Load Actuals", "Import Data", "Row 1423 rejected: invalid member 'Acct_9999'"),
        ("Refresh Database", "Refresh Database", null),
        ("Push Data to Reporting", "Push Data", "Target cube is locked by another process"),
        ("Export Metadata", "Export Metadata", null),
        ("Run Allocation Rule", "Rules", "Script error at line 42"),
        ("Daily Backup", "Backup", null),
        ("Clear Forecast", "Clear Cube", null)
    ];

    public Task<JobsSnapshot> GetJobsAsync(CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var jobs = new List<Job>();
        var id = 1000;

        foreach (var (env, app) in Targets)
        {
            // Stable per target, but fresh for each hour so data looks live without being random per request.
            var rng = new Random(HashCode.Combine(env, app, now.Date, now.Hour));
            for (var i = 0; i < 12; i++)
            {
                var def = Definitions[rng.Next(Definitions.Length)];
                var start = now.AddMinutes(-rng.Next(5, 24 * 60));
                var duration = TimeSpan.FromSeconds(rng.Next(20, 1800));
                var roll = rng.Next(100);

                JobStatus status;
                DateTimeOffset? end = start + duration;
                string? details = null;

                if (start + duration > now || roll < 8)
                {
                    status = JobStatus.Running;
                    end = null;
                }
                else if (roll < 22 && def.Error is not null)
                {
                    status = JobStatus.Failed;
                    details = def.Error;
                }
                else if (roll < 26)
                {
                    status = JobStatus.Cancelled;
                }
                else
                {
                    status = JobStatus.Succeeded;
                }

                jobs.Add(new Job(
                    Id: (id++).ToString(),
                    Environment: env,
                    Application: app,
                    Name: def.Name,
                    Type: def.Type,
                    Status: status,
                    RawStatusCode: status switch
                    {
                        JobStatus.Running => -1,
                        JobStatus.Succeeded => 0,
                        JobStatus.Failed => 1,
                        _ => 3
                    },
                    RawStatusText: status.ToString(),
                    StartTime: start,
                    EndTime: end,
                    User: rng.Next(3) == 0 ? "svc.epm.batch" : "finance.user" + rng.Next(1, 5),
                    Details: details));
            }
        }

        var envs = Targets
            .Select(t => t.Env).Distinct()
            .Select(e => new EnvironmentStatus(e, true, null, now, jobs.Count(j => j.Environment == e)))
            .ToList();

        return Task.FromResult(new JobsSnapshot(jobs, envs));
    }
}
