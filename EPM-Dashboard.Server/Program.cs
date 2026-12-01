using System.Text.Json.Serialization;
using EPM_Dashboard.Server.Data;
using EPM_Dashboard.Server.Epm;
using EPM_Dashboard.Server.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();

// Oracle EPM integration. Environments come from dbo.Environment; credentials from Epm:Username / Epm:Password.
builder.Services.Configure<EpmOptions>(builder.Configuration.GetSection(EpmOptions.SectionName));
builder.Services.AddHttpClient(EpmClient.HttpClientName).AddStandardResilienceHandler();
builder.Services.AddSingleton<IEpmClient, EpmClient>();

builder.Services.AddSingleton<JobsService>();

// Local SQL Server store for synced jobs.
builder.Services.AddDbContextFactory<EpmDbContext>(o =>
    o.UseSqlServer(builder.Configuration.GetConnectionString("EpmDb")));
builder.Services.Configure<SyncOptions>(builder.Configuration.GetSection(SyncOptions.SectionName));
builder.Services.AddSingleton<JobSyncService>();
builder.Services.AddHostedService<JobSyncWorker>();

var app = builder.Build();

// Create the Job table in the existing Oracle-EPM database if it is missing (EnsureCreated cannot,
// because that database already has tables). The dashboard still starts if SQL Server is down.
try
{
    await using var db = await app.Services.GetRequiredService<IDbContextFactory<EpmDbContext>>().CreateDbContextAsync();
    var exists = await db.Database
        .SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM sys.tables WHERE name = 'Job'")
        .SingleAsync();
    if (exists == 0)
    {
        await db.GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
        app.Logger.LogInformation("Created table Job.");
    }
    else
    {
        // Column added after the first release of the table.
        await db.Database.ExecuteSqlRawAsync(
            "IF COL_LENGTH('dbo.Job','DefinitionJson') IS NULL ALTER TABLE dbo.Job ADD DefinitionJson nvarchar(max) NULL; " +
            "IF COL_LENGTH('dbo.Job','StatusJson') IS NULL ALTER TABLE dbo.Job ADD StatusJson nvarchar(max) NULL");
    }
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
