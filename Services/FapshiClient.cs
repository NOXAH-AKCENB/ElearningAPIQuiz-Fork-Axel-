using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace ElearningAPI.Services
{
    /// <summary>
    /// Client minimal de l'API Fapshi (paiements Mobile Money / Orange Money au Cameroun).
    /// Configuration : Fapshi:ApiUser, Fapshi:ApiKey, Fapshi:BaseUrl
    /// (https://sandbox.fapshi.com pour les tests, https://live.fapshi.com en production ;
    /// par défaut déduit de la clé : FAK_TEST_... = sandbox).
    /// </summary>
    public class FapshiClient
    {
        private readonly HttpClient _http;
        private readonly IConfiguration _config;
        private readonly ILogger<FapshiClient> _logger;

        public FapshiClient(HttpClient http, IConfiguration config, ILogger<FapshiClient> logger)
        {
            _http = http;
            _config = config;
            _logger = logger;
            _http.Timeout = TimeSpan.FromSeconds(30);
        }

        public bool IsConfigured =>
            !string.IsNullOrWhiteSpace(_config["Fapshi:ApiUser"]) && !string.IsNullOrWhiteSpace(_config["Fapshi:ApiKey"]);

        private string BaseUrl
        {
            get
            {
                var configured = _config["Fapshi:BaseUrl"];
                if (!string.IsNullOrWhiteSpace(configured)) return configured.TrimEnd('/');
                var key = _config["Fapshi:ApiKey"] ?? "";
                return key.StartsWith("FAK_TEST_") ? "https://sandbox.fapshi.com" : "https://live.fapshi.com";
            }
        }

        private HttpRequestMessage Request(HttpMethod method, string path)
        {
            var req = new HttpRequestMessage(method, BaseUrl + path);
            req.Headers.Add("apiuser", _config["Fapshi:ApiUser"]);
            req.Headers.Add("apikey", _config["Fapshi:ApiKey"]);
            return req;
        }

        public class InitiatePayRequest
        {
            [JsonPropertyName("amount")] public int Amount { get; set; }
            [JsonPropertyName("email")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Email { get; set; }
            [JsonPropertyName("redirectUrl")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? RedirectUrl { get; set; }
            [JsonPropertyName("userId")] public string? UserId { get; set; }
            [JsonPropertyName("externalId")] public string? ExternalId { get; set; }
            [JsonPropertyName("message")] public string? Message { get; set; }
        }

        public class InitiatePayResponse
        {
            [JsonPropertyName("message")] public string? Message { get; set; }
            [JsonPropertyName("link")] public string? Link { get; set; }
            [JsonPropertyName("transId")] public string? TransId { get; set; }
        }

        public class Transaction
        {
            [JsonPropertyName("transId")] public string? TransId { get; set; }
            [JsonPropertyName("status")] public string? Status { get; set; }
            [JsonPropertyName("medium")] public string? Medium { get; set; }
            [JsonPropertyName("amount")] public decimal Amount { get; set; }
            [JsonPropertyName("externalId")] public string? ExternalId { get; set; }
            [JsonPropertyName("userId")] public string? UserId { get; set; }
            [JsonPropertyName("financialTransId")] public string? FinancialTransId { get; set; }
        }

        public class FapshiException : Exception
        {
            public FapshiException(string message) : base(message) { }
        }

        public async Task<InitiatePayResponse> InitiatePayAsync(InitiatePayRequest body, CancellationToken ct = default)
        {
            using var req = Request(HttpMethod.Post, "/initiate-pay");
            req.Content = JsonContent.Create(body);
            using var res = await _http.SendAsync(req, ct);
            var text = await res.Content.ReadAsStringAsync(ct);

            if (!res.IsSuccessStatusCode)
            {
                _logger.LogWarning("Fapshi initiate-pay a échoué ({Status}) : {Body}", (int)res.StatusCode, text);
                throw new FapshiException("Le service de paiement a refusé la demande. Réessaie dans un instant.");
            }

            var data = System.Text.Json.JsonSerializer.Deserialize<InitiatePayResponse>(text);
            if (data?.Link == null || data.TransId == null)
                throw new FapshiException("Réponse inattendue du service de paiement.");
            return data;
        }

        public async Task<Transaction?> GetPaymentStatusAsync(string transId, CancellationToken ct = default)
        {
            using var req = Request(HttpMethod.Get, "/payment-status/" + Uri.EscapeDataString(transId));
            using var res = await _http.SendAsync(req, ct);
            if (!res.IsSuccessStatusCode)
            {
                _logger.LogWarning("Fapshi payment-status {TransId} : HTTP {Status}", transId, (int)res.StatusCode);
                return null;
            }
            return await res.Content.ReadFromJsonAsync<Transaction>(cancellationToken: ct);
        }
    }
}
