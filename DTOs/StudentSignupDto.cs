namespace ElearningAPI.DTOs
{
    public class StudentSignupDto
    {
        public string Name { get; set; } = default!;
        public string? Email { get; set; }     // optional
        public string? Phone { get; set; }     // optional
        public string Password { get; set; } = default!;

        public string? Country { get; set; }
        public string? City { get; set; }
        public string? SchoolName { get; set; }
        public string? ClassName { get; set; }

        // PHASE 2 : filière (niveau) et code de parrainage (facultatif)
        public Guid? LevelId { get; set; }
        /// <summary>Série de la classe : obligatoire si la classe en possède.</summary>
        public Guid? SerieId { get; set; }
        public string? ReferralCode { get; set; }

    }
}