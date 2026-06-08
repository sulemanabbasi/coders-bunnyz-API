using CoderBunny_API1.Data;
using CoderBunny_API1.Hubs;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

#region 🔧 Services

// Controllers + JSON settings
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    });

// Swagger
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Database
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

// SignalR
builder.Services.AddSignalR();

// ✅ CORS (IMPORTANT for frontend access)
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll",
        policy =>
        {
            policy
                .AllowAnyOrigin()
                .AllowAnyMethod()
                .AllowAnyHeader();
        });
});

#endregion

#region 🌐 Force External Access (IMPORTANT)

builder.WebHost.UseUrls("http://0.0.0.0:8082");

#endregion

var app = builder.Build();

#region 🚀 Middleware

// Swagger (enable always in dev)
app.UseSwagger();
app.UseSwaggerUI();

// Root test endpoint
app.MapGet("/", () => "CoderBunny API is running 🚀");

// ❌ Keep disabled for now (avoid HTTPS conflicts)
// app.UseHttpsRedirection();

// ✅ Enable CORS BEFORE authorization
app.UseCors("AllowAll");

app.UseAuthorization();

// Developer errors
app.UseDeveloperExceptionPage();

#endregion

#region 📡 Endpoints

app.MapControllers();

// SignalR Hub
app.MapHub<GameHub>("/gameHub");

#endregion

app.Run();