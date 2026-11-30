using System.Text.Json.Serialization;
using EPM_Dashboard.Server.Epm;
using EPM_Dashboard.Server.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();

// Oracle EPM integration. Epm:UseMock=true serves sample data; set false and configure Epm:Environments for live data.
builder.Services.Configure<EpmOptions>(builder.Configuration.GetSection(EpmOptions.SectionName));
builder.Services.AddHttpClient(EpmClient.HttpClientName).AddStandardResilienceHandler();

var useMock = builder.Configuration.GetValue($"{EpmOptions.SectionName}:UseMock", true);
if (useMock)
    builder.Services.AddSingleton<IEpmClient, MockEpmClient>();
else
    builder.Services.AddSingleton<IEpmClient, EpmClient>();

builder.Services.AddSingleton<JobsService>();

var app = builder.Build();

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
