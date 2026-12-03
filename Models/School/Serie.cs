namespace ElearningAPI.Models.School
{
    /// <summary>
    /// Série d'une classe (niveau) : « A4 », « C », « D »… pour la Première, la Terminale, etc.
    /// Un contenu (quiz, épreuve, chapitre) peut être réservé à une série ; sans série, il est commun
    /// à toute la classe.
    /// </summary>
    public class Serie
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Name { get; set; } = default!;
        public string? Description { get; set; }
        public int Order { get; set; }

        public Guid LevelId { get; set; }
        public Level Level { get; set; } = default!;
    }

    /// <summary>Contenu rattaché à une classe et, facultativement, à une série de cette classe.</summary>
    public interface ISerieScoped
    {
        Guid LevelId { get; }
        Guid? SerieId { get; }
    }
}

namespace ElearningAPI.Models.School
{
    /// <summary>
    /// Matières d'une série (le programme de la série). Une série sans aucune matière déclarée n'est pas restreinte :
    /// toutes les matières y sont permises, comme avant.
    /// </summary>
    public class SerieSubject
    {
        public Guid SerieId { get; set; }
        public Serie Serie { get; set; } = default!;
        public Guid SubjectId { get; set; }
        public Subject Subject { get; set; } = default!;
    }
}
