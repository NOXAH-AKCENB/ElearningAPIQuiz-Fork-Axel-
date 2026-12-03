using ElearningAPI.Models.Quiz;

namespace ElearningAPI.DTOs.Quiz
{
    public class QuizQuestionDto
    {
        public Guid QuestionId { get; set; }
        public string Statement { get; set; } = default!;
        public List<string> Options { get; set; } = new();
        public QuestionType Type { get; set; }
        public string? ImageUrl { get; set; }
        public string? Unit { get; set; }
    }
}
