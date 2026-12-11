using System.Text.Json.Serialization;
using Disputes.Application;
using Disputes.Domain;
using Disputes.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddDisputesInfrastructure(builder.Configuration);
builder.Services.AddHealthChecks().AddDbContextCheck<DisputesDbContext>();

var app = builder.Build();

// Domain rule violations become 422 ProblemDetails instead of 500s.
app.UseExceptionHandler(e => e.Run(async ctx =>
{
    var ex = ctx.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
    var (status, title) = ex is DomainException ? (422, ex.Message) : (500, "Unexpected error");
    await Results.Problem(title, statusCode: status).ExecuteAsync(ctx);
}));
if (app.Environment.IsDevelopment()) { app.UseSwagger(); app.UseSwaggerUI(); }
app.MapHealthChecks("/health");

// URL-segment versioning: v1 contract stays stable; breaking changes go to /api/v2.
var v1 = app.MapGroup("/api/v1/disputes").WithTags("Disputes v1");

v1.MapPost("/", async (OpenDisputeCommand cmd, DisputeCommands svc, CancellationToken ct) =>
{
    var view = await svc.OpenAsync(cmd, ct);
    return Results.Created($"/api/v1/disputes/{view.Id}", view);
});
v1.MapGet("/{id:guid}", async (Guid id, DisputeCommands svc, CancellationToken ct) =>
    await svc.GetAsync(id, ct) is { } v ? Results.Ok(v) : Results.NotFound());
v1.MapPost("/{id:guid}/investigation", async (Guid id, DisputeCommands svc, CancellationToken ct) =>
    await svc.StartInvestigationAsync(id, ct) is { } v ? Results.Ok(v) : Results.NotFound());
v1.MapPost("/{id:guid}/resolution", async (Guid id, ResolveBody body, DisputeCommands svc, CancellationToken ct) =>
    await svc.ResolveAsync(id, body.Outcome, ct) is { } v ? Results.Ok(v) : Results.NotFound());
v1.MapPost("/{id:guid}/rejection", async (Guid id, RejectBody body, DisputeCommands svc, CancellationToken ct) =>
    await svc.RejectAsync(id, body.Reason, ct) is { } v ? Results.Ok(v) : Results.NotFound());

app.Run();

public sealed record ResolveBody(Outcome Outcome);
public sealed record RejectBody(string Reason);
public partial class Program;
