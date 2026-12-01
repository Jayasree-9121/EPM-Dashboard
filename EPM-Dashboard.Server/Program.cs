using System.Text.Json.Serialization;
using EPM_Dashboard.Server.Contracts;
using EPM_Dashboard.Server.Epm;
using EPM_Dashboard.Server.Providers;
using EPM_Dashboard.Server.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();
builder.Services.AddMemoryCache();

// Oracle EPM integration. Environments come from dbo.Environment; credentials from Epm:Username / Epm:Password.
builder.Services.Configure<EpmOptions>(builder.Configuration.GetSection(EpmOptions.SectionName));
builder.Services.AddHttpClient(EpmClient.HttpClientName).AddStandardResilienceHandler();
builder.Services.AddSingleton<IEpmClient, EpmClient>();

builder.Services.AddSingleton<IDataAccessProvider, DataAccessProvider>();
builder.Services.AddSingleton<JobsService>();

builder.Services.Configure<SyncOptions>(builder.Configuration.GetSection(SyncOptions.SectionName));
builder.Services.AddSingleton<JobSyncService>();
builder.Services.AddHostedService<JobSyncWorker>();

var app = builder.Build();

// Create the Job table in the existing Oracle-EPM database if it is missing, and add columns introduced after the
// first release. The dashboard still starts if SQL Server is down.
try
{
    app.Services.GetRequiredService<IDataAccessProvider>().UpdateItem("""
        IF OBJECT_ID('dbo.Job', 'U') IS NULL
            CREATE TABLE dbo.Job (
                Id bigint IDENTITY(1,1) NOT NULL PRIMARY KEY,
                Environment nvarchar(100) NOT NULL,
                Application nvarchar(200) NOT NULL,
                JobId nvarchar(100) NOT NULL,
                JobName nvarchar(400) NOT NULL,
                JobType nvarchar(100) NOT NULL,
                UserName nvarchar(200) NULL,
                DefinitionJson nvarchar(max) NULL,
                Status nvarchar(20) NOT NULL,
                RawStatusCode int NULL,
                RawStatusText nvarchar(200) NULL,
                StatusJson nvarchar(max) NULL,
                StartTime datetimeoffset NULL,
                EndTime datetimeoffset NULL,
                Details nvarchar(max) NULL,
                FirstSeenUtc datetimeoffset NOT NULL,
                LastSyncedUtc datetimeoffset NOT NULL);
        IF COL_LENGTH('dbo.Job','DefinitionJson') IS NULL ALTER TABLE dbo.Job ADD DefinitionJson nvarchar(max) NULL;
        IF COL_LENGTH('dbo.Job','StatusJson') IS NULL ALTER TABLE dbo.Job ADD StatusJson nvarchar(max) NULL;
        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Job_Environment_Application_JobId' AND object_id = OBJECT_ID('dbo.Job'))
            CREATE UNIQUE INDEX IX_Job_Environment_Application_JobId ON dbo.Job (Environment, Application, JobId);
        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Job_StartTime' AND object_id = OBJECT_ID('dbo.Job'))
            CREATE INDEX IX_Job_StartTime ON dbo.Job (StartTime);
        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Job_Status' AND object_id = OBJECT_ID('dbo.Job'))
            CREATE INDEX IX_Job_Status ON dbo.Job (Status);
        """, new { });
}
catch (Exception ex)
{
    app.Logger.LogError(ex, "Could not initialise the SQL Server database; job sync will fail until it is reachable.");
}

app.UseDefaultFiles();
app.MapStaticAssets();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.MapControllers();

app.MapFallbackToFile("/index.html");

app.Run();
