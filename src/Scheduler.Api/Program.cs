using Scheduler.Api.Endpoints;
using Scheduler.Application.Scheduling;
using Scheduler.Infrastructure;
using Scheduler.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddHealthChecks().AddDbContextCheck<SchedulerDbContext>("database");

builder.Services.AddSingleton(TimeProvider.System); // the only source of "now"; tests replace it
builder.Services.AddScoped<BookingService>();
builder.Services.AddScoped<AppointmentService>();
builder.Services.AddScoped<AvailabilityService>();
builder.Services.AddProblemDetails(); // RFC 7807 for errors, including unhandled exceptions (500)

var app = builder.Build();

await app.Services.InitializeDatabaseAsync(seedDemoData: app.Environment.IsDevelopment());

app.UseExceptionHandler();
app.UseStatusCodePages();

app.MapHealthChecks("/health"); // 200 when the database is reachable, 503 when it is not
app.MapAppointmentEndpoints();
app.MapAvailabilityEndpoints();

app.Run();

public partial class Program;
