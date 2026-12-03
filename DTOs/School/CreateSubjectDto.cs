public class CreateSubjectDto
{
    public string Name { get; set; } = default!;
    public string? Description { get; set; }
    /// <summary>"" (commune), "fr" ou "en".</summary>
    public string? System { get; set; }
}
