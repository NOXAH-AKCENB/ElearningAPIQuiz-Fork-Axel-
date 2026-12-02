using ElearningAPI.Models;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Helpers
{
    /// <summary>
    /// Crée le premier administrateur au démarrage si la configuration le demande
    /// (Bootstrap:AdminEmail, Bootstrap:AdminPassword, Bootstrap:AdminName) et qu'aucun admin n'existe.
    /// Ne modifie jamais un compte existant.
    /// </summary>
    public static class BootstrapAdmin
    {
        public static async Task EnsureAsync(IServiceProvider services, IConfiguration config, ILogger logger)
        {
            var email = config["Bootstrap:AdminEmail"]?.Trim();
            var password = config["Bootstrap:AdminPassword"];
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
                return;

            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (await db.Users.AnyAsync(u => u.Role == "Admin"))
                return;
            if (password.Length < 8)
            {
                logger.LogWarning("Bootstrap admin ignoré : mot de passe trop court (8 caractères minimum).");
                return;
            }
            if (await db.Users.AnyAsync(u => u.Email == email))
            {
                logger.LogWarning("Bootstrap admin ignoré : l'email {Email} est déjà utilisé.", email);
                return;
            }

            var name = config["Bootstrap:AdminName"] ?? "Administrateur";
            var admin = new Admin
            {
                Name = name,
                Email = email,
                PasswordHash = PasswordHasher.Hash(password),
                Role = "Admin",
            };
            db.Admins.Add(admin);
            await db.SaveChangesAsync();

            db.Users.Add(new User
            {
                Id = admin.Id,
                Name = name,
                Email = email,
                PasswordHash = admin.PasswordHash,
                Role = "Admin",
                UserType = "Admin",
                CreatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
            logger.LogInformation("Premier administrateur créé : {Email}", email);
        }
    }
}
