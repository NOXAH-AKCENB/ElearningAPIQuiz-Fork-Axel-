using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ElearningAPI.Services
{
    /// <summary>
    /// Notifications natives Android via Firebase Cloud Messaging (API HTTP v1).
    /// Config : Fcm:ServiceAccountJson (contenu du fichier JSON du compte de service) ou
    /// Fcm:ServiceAccountFile (chemin). Sans configuration, l'envoi est simplement ignoré.
    /// </summary>
    public class FcmClient
    {
        public enum Result { Sent, Unregistered, Failed, Disabled }

        private readonly HttpClient _http;
        private readonly IConfiguration _config;
        private readonly ILogger<FcmClient> _log;
        private static string? _token; private static DateTime _tokenExpiry;
        private static readonly SemaphoreSlim Lock = new(1, 1);

        public FcmClient(HttpClient http, IConfiguration config, ILogger<FcmClient> log)
        { _http = http; _config = config; _log = log; }

        private JsonElement? LoadAccount()
        {
            var json = _config["Fcm:ServiceAccountJson"];
            if (string.IsNullOrWhiteSpace(json))
            {
                var file = _config["Fcm:ServiceAccountFile"];
                if (!string.IsNullOrWhiteSpace(file) && File.Exists(file)) json = File.ReadAllText(file);
            }
            if (string.IsNullOrWhiteSpace(json)) return null;
            json = json.Trim();
            if (!json.StartsWith("{"))   // secret fourni en base64 (une seule ligne, plus simple à transmettre)
            {
                try { json = Encoding.UTF8.GetString(Convert.FromBase64String(json)); }
                catch { _log.LogWarning("Compte de service FCM : ni JSON ni base64"); return null; }
            }
            try { return JsonDocument.Parse(json).RootElement.Clone(); }
            catch (Exception ex) { _log.LogWarning(ex, "Compte de service FCM illisible"); return null; }
        }

        public bool IsConfigured => LoadAccount() != null;

        private static string B64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        private async Task<string?> AccessTokenAsync(JsonElement acc)
        {
            await Lock.WaitAsync();
            try
            {
                if (_token != null && DateTime.UtcNow < _tokenExpiry.AddMinutes(-2)) return _token;
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var header = B64Url(Encoding.UTF8.GetBytes("{\"alg\":\"RS256\",\"typ\":\"JWT\"}"));
                var claims = B64Url(JsonSerializer.SerializeToUtf8Bytes(new
                {
                    iss = acc.GetProperty("client_email").GetString(),
                    scope = "https://www.googleapis.com/auth/firebase.messaging",
                    aud = "https://oauth2.googleapis.com/token",
                    iat = now, exp = now + 3600,
                }));
                using var rsa = RSA.Create();
                rsa.ImportFromPem(acc.GetProperty("private_key").GetString());
                var sig = B64Url(rsa.SignData(Encoding.UTF8.GetBytes($"{header}.{claims}"), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
                var res = await _http.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                    ["assertion"] = $"{header}.{claims}.{sig}",
                }));
                var body = await res.Content.ReadAsStringAsync();
                if (!res.IsSuccessStatusCode) { _log.LogWarning("Jeton FCM refusé : {Body}", body); return null; }
                var doc = JsonDocument.Parse(body).RootElement;
                _token = doc.GetProperty("access_token").GetString();
                _tokenExpiry = DateTime.UtcNow.AddSeconds(doc.GetProperty("expires_in").GetInt32());
                return _token;
            }
            catch (Exception ex) { _log.LogWarning(ex, "Jeton FCM impossible à obtenir"); return null; }
            finally { Lock.Release(); }
        }

        public async Task<Result> SendAsync(string deviceToken, string title, string body, string url)
        {
            var acc = LoadAccount();
            if (acc == null) return Result.Disabled;
            var token = await AccessTokenAsync(acc.Value);
            if (token == null) return Result.Failed;
            var project = acc.Value.GetProperty("project_id").GetString();
            var req = new HttpRequestMessage(HttpMethod.Post, $"https://fcm.googleapis.com/v1/projects/{project}/messages:send")
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    message = new
                    {
                        token = deviceToken,
                        notification = new { title, body },
                        data = new Dictionary<string, string> { ["url"] = url },
                        android = new { priority = "HIGH" },
                    },
                }), Encoding.UTF8, "application/json"),
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            try
            {
                var res = await _http.SendAsync(req);
                if (res.IsSuccessStatusCode) return Result.Sent;
                var text = await res.Content.ReadAsStringAsync();
                if (res.StatusCode == System.Net.HttpStatusCode.NotFound || text.Contains("UNREGISTERED") || text.Contains("INVALID_ARGUMENT"))
                    return Result.Unregistered;
                _log.LogWarning("FCM {Status} : {Body}", (int)res.StatusCode, text);
                return Result.Failed;
            }
            catch (Exception ex) { _log.LogWarning(ex, "Échec d'envoi FCM"); return Result.Failed; }
        }
    }
}
