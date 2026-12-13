using System.Security.Cryptography;
using System.Text;

namespace ElearningAPI.Helpers
{
    /// <summary>Liens signés et temporaires vers les médias des fiches de cours (vidéo, audio, PDF, image).</summary>
    public static class MediaLinks
    {
        public static TimeSpan Lifetime = TimeSpan.FromHours(4);

        public static string Create(Guid mediaId, IConfiguration config)
        {
            var exp = DateTimeOffset.UtcNow.Add(Lifetime).ToUnixTimeSeconds();
            return $"/api/lessons/media/{mediaId}/file?exp={exp}&sig={Sign(mediaId, exp, config)}";
        }

        public static bool Verify(Guid mediaId, long exp, string? sig, IConfiguration config)
        {
            if (string.IsNullOrEmpty(sig) || DateTimeOffset.UtcNow.ToUnixTimeSeconds() > exp) return false;
            return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sign(mediaId, exp, config)), Encoding.ASCII.GetBytes(sig));
        }

        private static string Sign(Guid mediaId, long exp, IConfiguration config)
        {
            var key = Encoding.UTF8.GetBytes("media-link:" + config["Jwt:Secret"]);
            return Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{mediaId:N}.{exp}"))).ToLowerInvariant();
        }
    }
}
