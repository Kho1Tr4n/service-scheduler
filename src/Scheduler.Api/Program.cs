using Scheduler.Infrastructure;
using Scheduler.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddHealthChecks().AddDbContextCheck<SchedulerDbContext>("database");

var app = builder.Build();

await app.Services.InitializeDatabaseAsync(seedDemoData: app.Environment.IsDevelopment());

app.MapHealthChecks("/health"); // 200 when the database is reachable, 503 when it is not

app.Run();

public partial class Program;
