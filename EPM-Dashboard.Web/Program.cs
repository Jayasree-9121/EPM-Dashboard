using System.Diagnostics;

var builder = WebApplication.CreateBuilder(args);

var app = builder.Build();

// In Development, rebuild the React client into wwwroot on every file save,
// so UI changes show up on this same port with just a browser refresh.
if (app.Environment.IsDevelopment())
{
    var watcher = Process.Start(new ProcessStartInfo
    {
        FileName = "cmd.exe",
        Arguments = "/c npm run watch",
        WorkingDirectory = Path.Combine(app.Environment.ContentRootPath, "ClientApp"),
        UseShellExecute = false,
    });
    app.Lifetime.ApplicationStopping.Register(() =>
    {
        try { watcher?.Kill(entireProcessTree: true); } catch { }
    });
}

app.UseDefaultFiles();
app.UseStaticFiles();

app.Run();
