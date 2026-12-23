using dotenv.net;
using ElearningAPI.Services;
using ElearningAPI.Settings;
using ElearningAPI.Helpers;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Caching.Memory;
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

// DATABASE : Database:Provider = "Sqlite" ou "SqlServer".
// Par défaut : SQLite en Development, SQL Server ailleurs. Les migrations du projet sont
// générées pour SQLite : le déploiement Docker utilise donc SQLite (fichier sur volume).
builder.Services.AddDbContext<AppDbContext>(options =>
{
    var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
    var provider = builder.Configuration["Database:Provider"]
        ?? (builder.Environment.IsDevelopment() ? "Sqlite" : "SqlServer");

    if (provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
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

// Derrière un proxy inverse (Caddy, nginx) : retrouver l'IP réelle du client, utilisée par
// les quotas invités et la limitation de débit. À n'activer que si l'API n'est joignable
// QUE par le proxy (cas du docker-compose fourni), sinon l'en-tête peut être falsifié.
if (builder.Configuration.GetValue("ReverseProxy:TrustForwardedHeaders", false))
{
    builder.Services.Configure<ForwardedHeadersOptions>(o =>
    {
        o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        o.KnownNetworks.Clear();
        o.KnownProxies.Clear();
        o.ForwardLimit = 1;
    });
}

// Controllers
builder.Services.AddControllers();
// Faible débit : réponses JSON/texte compressées (Brotli puis gzip).
builder.Services.AddResponseCompression(o =>
{
    o.EnableForHttps = true;
    o.Providers.Add<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProvider>();
    o.Providers.Add<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProvider>();
});
builder.Services.Configure<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Fastest);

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

    // Un compte désactivé (admin, école) ou supprimé perd l'accès tout de suite, sans attendre l'expiration du jeton (1 h).
    // Résultat mis en cache 30 s pour ne pas interroger la base à chaque requête.
    options.Events = new JwtBearerEvents
    {
        OnTokenValidated = async ctx =>
        {
            var id = ctx.Principal?.GetUserId();
            if (id == null) { ctx.Fail("Invalid token"); return; }
            var cache = ctx.HttpContext.RequestServices.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>();
            if (!cache.TryGetValue($"acct-active:{id}", out bool active))
            {
                var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                active = await db.Users.AsNoTracking().AnyAsync(u => u.Id == id && u.IsActive);
                cache.Set($"acct-active:{id}", active, TimeSpan.FromSeconds(30));
            }
            if (!active) ctx.Fail("Account disabled or deleted");
        }
    };
});
builder.Services.AddMemoryCache();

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

// PHASE 2 : règles d'accès (freemium par filière), abonnements, paiements Fapshi, parrainage
builder.Services.AddScoped<AccessService>();
builder.Services.AddScoped<SubscriptionService>();
builder.Services.AddScoped<BadgeService>();
builder.Services.AddScoped<InstitutionService>();
builder.Services.AddHttpClient<FcmClient>();
builder.Services.AddScoped<PushService>();
builder.Services.AddHostedService<ReminderService>();
builder.Services.AddHostedService<PaymentReconcileService>();
builder.Services.AddSingleton<SchoolDigestService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<SchoolDigestService>());
builder.Services.AddHttpClient<FapshiClient>();

var app = builder.Build();

// Appliquer les migrations au démarrage si demandé (Database__MigrateOnStartup=true)
if (app.Configuration.GetValue("Database:MigrateOnStartup", false))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.Migrate();
}

// Premier administrateur créé au démarrage (Bootstrap:AdminEmail / AdminPassword) :
// évite qu'un inconnu ne le crée via signup-admin sur un serveur fraîchement déployé.
await BootstrapAdmin.EnsureAsync(app.Services, app.Configuration, app.Logger);

if (app.Configuration.GetValue("ReverseProxy:TrustForwardedHeaders", false))
    app.UseForwardedHeaders();

// Swagger
app.UseSwagger();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "Elearning Smart Learn Quiz APP API V1");
    options.RoutePrefix = string.Empty;
});

// CORS
app.UseResponseCompression();
app.UseCors("AllowAll");

// Auth
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// Fichiers statiques : uniquement les avatars. PHASE 2 : les PDF d'épreuves ne sont plus
// servis en accès direct (quotas) ; ils passent par /api/Epreuve/{id}/file (lien signé).
var avatarsPath = Path.Combine(Directory.GetCurrentDirectory(), "Uploads", "Avatars");
Directory.CreateDirectory(avatarsPath);
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(avatarsPath),
    RequestPath = "/Uploads/Avatars",
    OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "public, max-age=86400"
});

// Schémas des questions (images téléversées par l'admin ; noms de fichiers aléatoires).
var questionImagesPath = Path.Combine(Directory.GetCurrentDirectory(), "Uploads", "QuestionImages");
Directory.CreateDirectory(questionImagesPath);
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(questionImagesPath),
    RequestPath = "/Uploads/QuestionImages",
    // Noms de fichiers aléatoires : une image ne change jamais.
    OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "public, max-age=2592000, immutable"
});

// API
app.MapControllers();

// Rendre l’API accessible depuis l’extérieur
app.Urls.Add("http://0.0.0.0:5000");

app.Run();
