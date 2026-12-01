using System.Net.Http.Headers;
using System.Text;
using EPM_Dashboard.Server.Contracts;
using EPM_Dashboard.Server.Providers;

var builder = WebApplication.CreateBuilder(args);

// Register services
builder.Services.AddControllers();
builder.Services.AddOpenApi();

// Named HttpClient for the Oracle EPM REST API (registers IHttpClientFactory)
builder.Services.AddHttpClient(JobProvider.HttpClientName, client =>
{
    var epm = builder.Configuration.GetSection("Epm");

    var baseUrl = epm["BaseUrl"] ?? throw new InvalidOperationException("Epm:BaseUrl is not configured.");
    client.BaseAddress = new Uri(baseUrl);

    // Basic auth, e.g. "domain.user" + password. Keep these in user-secrets / env vars, not appsettings.
    var user = epm["Username"];
    var password = epm["Password"];
    if (!string.IsNullOrEmpty(user))
    {
        var token = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{password}"));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", token);
    }
});

// Dependency Injection
builder.Services.AddSingleton<IJobProvider, JobProvider>();
builder.Services.AddSingleton<IJobCache, JobCache>();
builder.Services.AddHostedService<JobCacheWarmup>();

var app = builder.Build();

// Middleware and endpoint configuration
app.UseDefaultFiles();
app.MapStaticAssets();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

// API endpoints
app.MapControllers();

// React fallback
app.MapFallbackToFile("/index.html");

app.Run();
