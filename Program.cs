using dotenv.net;
using ElearningAPI.Services;
using ElearningAPI.Settings;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using System.Text;
using System.Threading.RateLimiting;

DotEnv.Load();

var builder = WebApplication.CreateBuilder(args);

// La configuration (appsettings.json, appsettings.{Environment}.json, puis variables
// d'environnement et .env) est déjà chargée par CreateBuilder, dans cet ordre.
// Ne pas recharger appsettings.json ici : il écraserait les variables d'environnement
// qui portent les secrets (Jwt__Secret, EmailSettings__Password, ...).

// DATABASE : SQLite en Development, SQL Server en Production
builder.Services.AddDbContext<AppDbContext>(options =>
{
    var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");

    if (builder.Environment.IsDevelopment())
    {
        // SQLite en local
        options.UseSqlite(connectionString);
    }
    else
    {
        // SQL Server Express sur VPS
        options.UseSqlServer(connectionString);
    }
});

// Controllers
builder.Services.AddControllers();

// JWT AUTH
builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    var key = builder.Configuration["Jwt:Secret"];
    if (string.IsNullOrEmpty(key) || Encoding.UTF8.GetByteCount(key) < 32)
        throw new Exception("Jwt:Secret is missing or shorter than 32 bytes. Set the Jwt__Secret environment variable.");

    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = builder.Configuration["Jwt:Issuer"],
        ValidAudience = builder.Configuration["Jwt:Audience"],
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key))
    };
});

// Swagger + JWT
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SchemaFilter<GuidSchemaFilter>();

    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.ApiKey,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Entrer : Bearer {votre_token}"
    });

    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            new string[]{}
        }
    });
});

// CORS
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyHeader()
              .AllowAnyMethod();
    });
});

// Limitation de débit sur l'authentification (force brute des mots de passe et des OTP).
// Attention : derrière un reverse proxy (nginx), configurer les en-têtes transférés,
// sinon tous les clients partagent l'adresse IP du proxy.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = builder.Configuration.GetValue("RateLimiting:AuthPermitPerMinute", 20),
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

// Email Service
builder.Services.Configure<EmailSettings>(
    builder.Configuration.GetSection("EmailSettings"));

builder.Services.AddScoped<IEmailService, EmailService>();

var app = builder.Build();

// Appliquer les migrations au démarrage si demandé (Database__MigrateOnStartup=true)
if (app.Configuration.GetValue("Database:MigrateOnStartup", false))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.Migrate();
}

// Swagger
app.UseSwagger();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "Elearning Smart Learn Quiz APP API V1");
    options.RoutePrefix = string.Empty;
});

// CORS
app.UseCors("AllowAll");

// Auth
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// Fichiers statiques (PDF)
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(
        Path.Combine(Directory.GetCurrentDirectory(), "Uploads")),
    RequestPath = "/Uploads"
});

// API
app.MapControllers();

// Rendre l’API accessible depuis l’extérieur
app.Urls.Add("http://0.0.0.0:5000");

app.Run();
