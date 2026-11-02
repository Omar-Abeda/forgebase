using Forgebase.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration
    .AddJsonFile("appsettings.Smtp.Local.json", optional: true, reloadOnChange: true)
    .AddEnvironmentVariables()
    .AddCommandLine(args);

// --- Register services (the DI container) ---
//builder.Services.AddApplication();                          // from Application layer
builder.Services.AddInfrastructure(builder.Configuration); // from Infrastructure layer (DbContext, repos)

builder.Services.AddOpenApi(); // native OpenAPI doc generation (.NET 10)

builder.Services.AddControllers()
    .AddJsonOptions(options =>
        options.JsonSerializerOptions.Converters.Add(
            new System.Text.Json.Serialization.JsonStringEnumConverter()));

var app = builder.Build();

// --- Configure the HTTP request pipeline (middleware) ---
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi(); // serves the spec at /openapi/v1.json
}

app.UseHttpsRedirection();
//app.UseAuthentication();   // only if you've set up auth
//app.UseAuthorization();
app.MapControllers();

app.Run();
