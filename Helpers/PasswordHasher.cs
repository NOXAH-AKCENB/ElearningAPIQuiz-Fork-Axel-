using System.Security.Cryptography;
using System.Text;

namespace ElearningAPI.Helpers
{
    /// <summary>
    /// Hachage des mots de passe avec PBKDF2-SHA256 salé.
    /// Format stocké : "pbkdf2${iterations}${sel base64}${hash base64}".
    /// Les anciens hachages SHA-256 non salés restent acceptés à la vérification
    /// et doivent être remplacés (voir <see cref="NeedsRehash"/>) à la connexion suivante.
    /// </summary>
    public static class PasswordHasher
    {
        private const string Prefix = "pbkdf2";
        private const int Iterations = 210_000;
        private const int SaltSize = 16;
        private const int KeySize = 32;

        public static string Hash(string password)
        {
            var salt = RandomNumberGenerator.GetBytes(SaltSize);
            var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, KeySize);
            return $"{Prefix}${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(key)}";
        }

        public static bool Verify(string? storedHash, string? password)
        {
            if (string.IsNullOrEmpty(storedHash) || password == null)
                return false;

            var parts = storedHash.Split('$');
            if (parts.Length == 4 && parts[0] == Prefix && int.TryParse(parts[1], out var iterations))
            {
                byte[] salt, expected;
                try
                {
                    salt = Convert.FromBase64String(parts[2]);
                    expected = Convert.FromBase64String(parts[3]);
                }
                catch (FormatException)
                {
                    return false;
                }

                var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
                return CryptographicOperations.FixedTimeEquals(actual, expected);
            }

            // Ancien format : SHA-256 non salé, encodé en base64.
            var legacy = Encoding.UTF8.GetBytes(LegacySha256(password));
            return CryptographicOperations.FixedTimeEquals(legacy, Encoding.UTF8.GetBytes(storedHash));
        }

        public static bool NeedsRehash(string? storedHash) =>
            storedHash == null || !storedHash.StartsWith(Prefix + "$", StringComparison.Ordinal);

        /// <summary>
        /// Empreinte déterministe pour des valeurs à courte durée de vie
        /// (codes OTP), qui doivent pouvoir être recherchées en base.
        /// </summary>
        public static string HashOtp(string otp) => LegacySha256(otp);

        private static string LegacySha256(string value) =>
            Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }
}
