namespace ElearningAPI.DTOs
{
    public class VerifyOtpDto
    {
        public string Otp { get; set; } = default!;

        // Optionnel (rétrocompatible) : limite la vérification au compte de cet email.
        public string? Email { get; set; }
    }
}
