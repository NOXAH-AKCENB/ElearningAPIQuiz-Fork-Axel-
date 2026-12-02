namespace ElearningAPI.DTOs
{
    public class ResetPasswordDto
    {
        public string Otp { get; set; } = default!;
        public string NewPassword { get; set; } = default!;
        public string ConfirmPassword { get; set; } = default!;

        // Optionnel (rétrocompatible) : limite la réinitialisation au compte de cet email.
        public string? Email { get; set; }
    }
}
