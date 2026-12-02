using System.Security.Cryptography;
using System.Text;

namespace ElearningAPI.Helpers
{
    /// <summary>
    /// Liens temporaires signés vers le PDF d'une épreuve : les fichiers ne sont plus
    /// servis directement depuis /Uploads/Epreuves (sinon les quotas seraient contournables).
    /// </summary>
    public static class PdfLinks
    {
        public static TimeSpan Lifetime = TimeSpan.FromHours(2);

        public static string Create(Guid epreuveId, IConfiguration config)
        {
            var exp = DateTimeOffset.UtcNow.Add(Lifetime).ToUnixTimeSeconds();
            return $"/api/Epreuve/{epreuveId}/file?exp={exp}&sig={Sign(epreuveId, exp, config)}";
        }

        public static bool Verify(Guid epreuveId, long exp, string? sig, IConfiguration config)
        {
            if (string.IsNullOrEmpty(sig) || DateTimeOffset.UtcNow.ToUnixTimeSeconds() > exp)
                return false;

            var expected = Encoding.ASCII.GetBytes(Sign(epreuveId, exp, config));
            var given = Encoding.ASCII.GetBytes(sig);
            return CryptographicOperations.FixedTimeEquals(expected, given);
        }

        private static string Sign(Guid epreuveId, long exp, IConfiguration config)
        {
            var key = Encoding.UTF8.GetBytes("pdf-link:" + config["Jwt:Secret"]);
            var data = Encoding.UTF8.GetBytes($"{epreuveId:N}.{exp}");
            return Convert.ToHexString(HMACSHA256.HashData(key, data)).ToLowerInvariant();
        }
    }
}
