using Microsoft.AspNetCore.HttpOverrides;
using Musically.API.Health;
using Npgsql;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
	options.ForwardedHeaders = ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
	options.ForwardLimit = 2;
	options.KnownIPNetworks.Clear();
	options.KnownProxies.Clear();
});

string? connectionString = builder.Configuration["DBConnectionString"];
if (!string.IsNullOrWhiteSpace(connectionString))
{
	builder.Services.AddNpgsqlDataSource(connectionString);
}

string[] allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options =>
{
	options.AddDefaultPolicy(policy =>
	{
		if (allowedOrigins.Length > 0)
		{
			policy.WithOrigins(allowedOrigins)
				.AllowAnyHeader()
				.AllowAnyMethod()
				.AllowCredentials();
		}
	});
});

WebApplication app = builder.Build();

app.UseForwardedHeaders();

if (app.Environment.IsDevelopment())
{
	app.MapOpenApi();
}

app.UseCors();

static async Task<IResult> CheckHealthAsync(IServiceProvider services, CancellationToken cancellationToken)
{
	NpgsqlDataSource? dataSource = services.GetService<NpgsqlDataSource>();
	if (dataSource is null)
	{
		return Results.Ok(HealthStatusBuilder.Build(false, false, DateTimeOffset.UtcNow));
	}

	try
	{
		await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
		await using NpgsqlCommand command = new("SELECT 1;", connection);
		_ = await command.ExecuteScalarAsync(cancellationToken);
		return Results.Ok(HealthStatusBuilder.Build(true, true, DateTimeOffset.UtcNow));
	}
	catch
	{
		return Results.Json(
			HealthStatusBuilder.Build(true, false, DateTimeOffset.UtcNow),
			statusCode: StatusCodes.Status503ServiceUnavailable);
	}
}

app.MapGet("/health", CheckHealthAsync);
app.MapGet("/api/health", CheckHealthAsync);

app.Run();
