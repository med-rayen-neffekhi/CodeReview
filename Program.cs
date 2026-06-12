// Program.cs: configure the web host and register the application services.
// This file sets up the ASP.NET Core pipeline, dependency injection, and Swagger.
using AICodeReviewerAgent.Controllers;
using AICodeReviewerAgent.Services;
using Microsoft.OpenApi.Models;

// Create a WebApplication builder for configuring ASP.NET Core services and middleware
var builder = WebApplication.CreateBuilder(args);

// Load environment variables into the configuration (for API keys, secrets, etc.)
builder.Configuration.AddEnvironmentVariables();

// Register HttpClientFactory for making HTTP requests throughout the app
builder.Services.AddHttpClient();

// Register service interfaces with their implementations using dependency injection
builder.Services.AddScoped<IGitHubService, GitHubService>();
builder.Services.AddScoped<IGeminiService, GeminiService>();
builder.Services.AddScoped<IReviewService, ReviewService>();
builder.Services.AddScoped<ICommentService, CommentService>();
builder.Services.AddScoped<IInteractionService, InteractionService>();

// Add controllers and configure Newtonsoft.Json for JSON serialization
builder.Services.AddControllers().AddNewtonsoftJson();

// Add support for endpoint documentation
builder.Services.AddEndpointsApiExplorer();

// Configure Swagger generation with custom documentation
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "AI Code Reviewer Agent", Version = "v1" });
});

// Build the application pipeline
var app = builder.Build();

// Configure middleware based on environment (development vs production)
if (app.Environment.IsDevelopment())
{
    // In development: show detailed exception info
    app.UseDeveloperExceptionPage();
    // Enable Swagger JSON endpoint
    app.UseSwagger();
    // Enable Swagger UI for interactive documentation
    app.UseSwaggerUI();
}

// Redirect HTTP requests to HTTPS for security
app.UseHttpsRedirection();
// Enable authorization middleware
app.UseAuthorization();
// Map controller routes to HTTP endpoints
app.MapControllers();

// Start the application and listen for HTTP requests
app.Run();
