using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using SivayaanCrm.Api.Data;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers().AddJsonOptions(o =>
{
    o.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
});
// Relative SQLite paths resolve against the app folder (IIS may start the process elsewhere).
var dbPath = builder.Configuration["Database:Path"] ?? "crm.db";
if (!Path.IsPathRooted(dbPath)) dbPath = Path.Combine(builder.Environment.ContentRootPath, dbPath);
builder.Services.AddDbContext<CrmDb>(o => o.UseSqlite(builder.Configuration.GetConnectionString("Crm") ?? $"Data Source={dbPath}"));

// Allowed browser origins (the Cloudflare Pages URL in production) come from Cors:Origins.
var origins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:5173", "http://127.0.0.1:5173"];
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();
using (var scope = app.Services.CreateScope())
    Seeder.Run(scope.ServiceProvider.GetRequiredService<CrmDb>(), Path.Combine(AppContext.BaseDirectory, "Data", "seed.json"));

app.UseCors();
app.MapControllers();
app.Run();
