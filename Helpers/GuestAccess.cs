namespace ElearningAPI.Helpers
{
    /// <summary>
    /// Règles d'accès du mode invité (phase 1) : les quotas sont configurables
    /// dans la section "GuestLimits" de la configuration.
    /// </summary>
    public static class GuestAccess
    {
        public const string LimitErrorCode = "GUEST_LIMIT";

        public static string ClientIp(HttpContext context) =>
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        public static int CorrectedEpreuvesLimit(IConfiguration config) =>
            config.GetValue("GuestLimits:CorrectedEpreuves", 5);

        public static int CorrectedQuizzesLimit(IConfiguration config) =>
            config.GetValue("GuestLimits:CorrectedQuizzes", 5);

        public static object LimitReached(string message, int limit) => new
        {
            code = LimitErrorCode,
            message,
            limit
        };
    }
}
