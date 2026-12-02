using ElearningAPI.Helpers;
using ElearningAPI.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers
{
    public class FavoriteRequestDto
    {
        public string ItemType { get; set; } = Favorite.TypeEpreuve;
        public Guid ItemId { get; set; }
    }

    /// <summary>
    /// Favoris de l'utilisateur connecté : épreuves et quiz.
    /// </summary>
    [ApiController]
    [Authorize]
    [Route("api/[controller]")]
    public class FavoritesController : ControllerBase
    {
        private readonly AppDbContext _db;

        public FavoritesController(AppDbContext db)
        {
            _db = db;
        }

        private static string? NormalizeType(string? type) => type?.Trim().ToLowerInvariant() switch
        {
            Favorite.TypeEpreuve => Favorite.TypeEpreuve,
            Favorite.TypeQuiz => Favorite.TypeQuiz,
            _ => null
        };

        // GET /api/Favorites
        [HttpGet]
        public async Task<IActionResult> GetFavorites()
        {
            var userId = User.GetUserId();
            if (userId == null) return Unauthorized("Invalid token");

            var favorites = await _db.Favorites
                .Where(f => f.UserId == userId.Value)
                .OrderByDescending(f => f.CreatedAt)
                .ToListAsync();

            var epreuveIds = favorites.Where(f => f.ItemType == Favorite.TypeEpreuve).Select(f => f.ItemId).ToList();
            var quizIds = favorites.Where(f => f.ItemType == Favorite.TypeQuiz).Select(f => f.ItemId).ToList();

            var epreuves = await _db.Epreuves
                .Where(e => epreuveIds.Contains(e.Id))
                .Select(e => new { e.Id, e.Title, e.Year, e.IsCorrected, SubjectName = e.Subject.Name, LevelName = e.Level.Name })
                .ToDictionaryAsync(e => e.Id);

            var quizzes = await _db.Quizzes
                .Where(q => quizIds.Contains(q.Id))
                .Select(q => new { q.Id, q.Title, q.DurationMinutes, QuestionsCount = q.Questions.Count, SubjectName = q.Subject.Name, LevelName = q.Level.Name })
                .ToDictionaryAsync(q => q.Id);

            var result = favorites
                .Select(f => (object?)(f.ItemType == Favorite.TypeEpreuve
                    ? epreuves.TryGetValue(f.ItemId, out var e)
                        ? new { itemType = f.ItemType, itemId = f.ItemId, createdAt = f.CreatedAt, title = e.Title, subjectName = e.SubjectName, levelName = e.LevelName, year = e.Year, isCorrected = (bool?)e.IsCorrected, durationMinutes = (int?)null, questionsCount = (int?)null }
                        : null
                    : quizzes.TryGetValue(f.ItemId, out var q)
                        ? new { itemType = f.ItemType, itemId = f.ItemId, createdAt = f.CreatedAt, title = q.Title, subjectName = q.SubjectName, levelName = q.LevelName, year = (int?)null, isCorrected = (bool?)null, durationMinutes = (int?)q.DurationMinutes, questionsCount = (int?)q.QuestionsCount }
                        : null))
                .Where(x => x != null)
                .ToList();

            return Ok(result);
        }

        // POST /api/Favorites  { itemType: "epreuve" | "quiz", itemId }
        [HttpPost]
        public async Task<IActionResult> AddFavorite([FromBody] FavoriteRequestDto dto)
        {
            var userId = User.GetUserId();
            if (userId == null) return Unauthorized("Invalid token");

            var type = NormalizeType(dto.ItemType);
            if (type == null) return BadRequest("itemType must be 'epreuve' or 'quiz'");

            var exists = type == Favorite.TypeEpreuve
                ? await _db.Epreuves.AnyAsync(e => e.Id == dto.ItemId)
                : await _db.Quizzes.AnyAsync(q => q.Id == dto.ItemId);
            if (!exists) return NotFound("Item not found");

            var already = await _db.Favorites.AnyAsync(f => f.UserId == userId.Value && f.ItemType == type && f.ItemId == dto.ItemId);
            if (!already)
            {
                _db.Favorites.Add(new Favorite { UserId = userId.Value, ItemType = type, ItemId = dto.ItemId });
                await _db.SaveChangesAsync();
            }

            return Ok(new { message = "Added to favorites" });
        }

        // DELETE /api/Favorites/{itemType}/{itemId}
        [HttpDelete("{itemType}/{itemId:guid}")]
        public async Task<IActionResult> RemoveFavorite(string itemType, Guid itemId)
        {
            var userId = User.GetUserId();
            if (userId == null) return Unauthorized("Invalid token");

            var type = NormalizeType(itemType);
            var favorite = await _db.Favorites.FirstOrDefaultAsync(f => f.UserId == userId.Value && f.ItemType == type && f.ItemId == itemId);
            if (favorite != null)
            {
                _db.Favorites.Remove(favorite);
                await _db.SaveChangesAsync();
            }

            return Ok(new { message = "Removed from favorites" });
        }
    }
}
