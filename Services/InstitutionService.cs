using System.Security.Cryptography;
using ElearningAPI.Models.Billing;
using ElearningAPI.Models.Institutions;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Services
{
    /// <summary>Adhésion des élèves à un établissement et synchronisation de leurs abonnements.</summary>
    public class InstitutionService
    {
        private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // sans 0/O/1/I
        private readonly AppDbContext _db;
        public InstitutionService(AppDbContext db) => _db = db;

        public static string NewCode() => new(Enumerable.Range(0, 8).Select(_ => Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]).ToArray());

        public async Task<string> UniqueCodeAsync()
        {
            while (true)
            {
                var code = NewCode();
                if (!await _db.Institutions.AnyAsync(i => i.JoinCode == code)) return code;
            }
        }

        public static bool IsOpen(Institution i, DateTime now) => i.IsActive && i.EndsAt > now;

        public Task<int> MembersCountAsync(Guid institutionId) => _db.Students.CountAsync(s => s.InstitutionId == institutionId);

        /// <summary>Remplace les abonnements « établissement » d'un élève par ceux de l'établissement (classes et fin de contrat).</summary>
        public async Task GrantAsync(Guid studentId, Institution inst)
        {
            await _db.Subscriptions.Where(s => s.UserId == studentId && s.InstitutionId == inst.Id).ExecuteDeleteAsync();
            var now = DateTime.UtcNow;
            foreach (var l in inst.Levels)
                _db.Subscriptions.Add(new Subscription
                {
                    UserId = studentId, LevelId = l.LevelId, StartsAt = now, EndsAt = inst.EndsAt,
                    Source = Subscription.SourceInstitution, InstitutionId = inst.Id,
                });
            await _db.SaveChangesAsync();
        }

        /// <summary>Retire les abonnements offerts par l'établissement (un élève, ou tous si studentId est nul).</summary>
        public Task RevokeAsync(Guid institutionId, Guid? studentId = null) =>
            _db.Subscriptions.Where(s => s.InstitutionId == institutionId && (studentId == null || s.UserId == studentId)).ExecuteDeleteAsync();

        /// <summary>Après modification de l'établissement (classes, date de fin, activation) : met à jour tous ses membres.</summary>
        public async Task SyncMembersAsync(Institution inst)
        {
            var members = await _db.Students.Where(s => s.InstitutionId == inst.Id).Select(s => s.Id).ToListAsync();
            await RevokeAsync(inst.Id);
            if (!inst.IsActive) return;
            foreach (var id in members) await GrantAsync(id, inst);
        }
    }
}
