using System;
using ElearningAPI.Models.School;

namespace ElearningAPI.Models.Epreuve
{
    public class Epreuve
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        public string Title { get; set; } = default!;
        public string? PdfFile { get; set; }
        public bool IsCorrected { get; set; }
        public int? Year { get; set; }

        // NEW dynamic subject
        public Guid SubjectId { get; set; }
        public Subject Subject { get; set; } = default!;

        // NEW dynamic level
        public Guid LevelId { get; set; }
        public Level Level { get; set; } = default!;

        // PHASE 2 : un corrigé (IsCorrected = true) pointe vers le sujet qu'il corrige.
        // Un sujet a au plus un corrigé (index unique filtré sur SujetId).
        public Guid? SujetId { get; set; }
        public Epreuve? Sujet { get; set; }
    }
}
