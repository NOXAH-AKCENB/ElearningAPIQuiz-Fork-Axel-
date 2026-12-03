public class QuizUpdateDto
{
    public string Title { get; set; }
    public int DurationMinutes { get; set; }
    public Guid SubjectId { get; set; }
    public Guid LevelId { get; set; }
    public Guid? ChapterId { get; set; }
    public Guid? SerieId { get; set; }
}
