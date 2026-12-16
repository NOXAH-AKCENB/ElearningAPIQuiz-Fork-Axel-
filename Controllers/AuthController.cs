using ElearningAPI.DTOs;
using ElearningAPI.Helpers;
using ElearningAPI.Models;
using ElearningAPI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;

namespace ElearningAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [EnableRateLimiting("auth")]
    public class AuthController : ControllerBase
    {
        private readonly AppDbContext _db;
        private readonly IConfiguration _config;
        private readonly IEmailService _emailService;
        private readonly int _otpExpirationMinutes;
        private readonly SubscriptionService _subs;

        public AuthController(AppDbContext db, IConfiguration config, IEmailService emailService, SubscriptionService subs)
        {
            _db = db;
            _subs = subs;
            _config = config;
            _emailService = emailService;
            _otpExpirationMinutes = _config.GetValue<int>("OtpSettings:ExpirationMinutes");
        }

        // ---------------- SIGNUP STUDENT ----------------
        [HttpPost("signup-student")]
        public async Task<IActionResult> SignupStudent(StudentSignupDto dto)
        {
            if (dto == null)
                return BadRequest("Invalid request");

            if (string.IsNullOrWhiteSpace(dto.Name))
                return BadRequest("Name is required");

            if (string.IsNullOrWhiteSpace(dto.Email) && string.IsNullOrWhiteSpace(dto.Phone))
                return BadRequest("Email or phone is required");

            if (string.IsNullOrWhiteSpace(dto.Password))
                return BadRequest("Password is required");

            // Vérification email/phone dans Users
            if (!string.IsNullOrWhiteSpace(dto.Email) &&
                await _db.Users.AnyAsync(u => u.Email == dto.Email))
                return BadRequest("Email already exists");

            if (!string.IsNullOrWhiteSpace(dto.Phone) &&
                await _db.Users.AnyAsync(u => u.Phone == dto.Phone))
                return BadRequest("Phone already exists");

            // PHASE 2 : filière et parrain
            string? className = dto.ClassName;
            Guid? serieId = null;
            if (dto.LevelId.HasValue)
            {
                var level = await _db.Levels.FindAsync(dto.LevelId.Value);
                if (level == null)
                    return BadRequest("Filière inconnue.");
                var (serie, serieError) = await SerieRules.ResolveForStudentAsync(_db, level.Id, dto.SerieId);
                if (serieError != null)
                    return BadRequest(serieError);
                serieId = serie?.Id;
                className = SerieRules.ClassLabel(level, serie);
            }
            else if (dto.SerieId.HasValue)
                return BadRequest("Choisis d'abord ta classe.");

            Student? referrer = null;
            if (!string.IsNullOrWhiteSpace(dto.ReferralCode))
            {
                var code = dto.ReferralCode.Trim().ToUpperInvariant();
                referrer = await _db.Students.FirstOrDefaultAsync(s => s.ReferralCode == code);
                // Un code invalide n'empêche pas l'inscription : il est simplement ignoré.
            }

            // Student
            var student = new Student
            {
                Name = dto.Name,
                Email = dto.Email,
                Phone = dto.Phone,
                PasswordHash = PasswordHasher.Hash(dto.Password),
                Country = dto.Country ?? string.Empty,
                City = dto.City ?? string.Empty,
                SchoolName = dto.SchoolName ?? string.Empty,
                ClassName = className ?? string.Empty,
                LevelId = dto.LevelId,
                SerieId = serieId,
                ReferredById = referrer?.Id,
                ReferralCode = SubscriptionService.NewReferralCode(),
                Role = "Student",
                IsMember = false
            };

            _db.Students.Add(student);
            await _db.SaveChangesAsync();

            // User (login + JWT)
            var user = new User
            {
                Id = student.Id,
                Name = dto.Name,
                Email = dto.Email,
                Phone = dto.Phone,
                PasswordHash = student.PasswordHash,
                Role = "Student",
                UserType = "Student",
                CreatedAt = DateTime.UtcNow
            };

            _db.Users.Add(user);
            await _db.SaveChangesAsync();

            await _subs.RewardReferrerOnSignupAsync(student);

            return Ok(new
            {
                message = "Student created successfully",
                userId = student.Id,
                name = dto.Name,
                email = dto.Email,
                phone = dto.Phone,
                userType = "Student",
                role = "Student",
                code = 201
            });
        }

        // ---------------- SIGNUP ADMIN ----------------
        [HttpPost("signup-admin")]
        public async Task<IActionResult> SignupAdmin(AdminSignupDto dto)
        {
            if (dto == null)
                return BadRequest("Invalid request");

            // Seul le tout premier administrateur peut être créé sans être connecté.
            // Ensuite, il faut être administrateur pour en créer un autre.
            var adminExists = await _db.Users.AnyAsync(u => u.Role == "Admin");
            if (adminExists && !User.IsInRole("Admin"))
                return StatusCode(StatusCodes.Status403Forbidden, "Only an administrator can create another administrator.");

            if (string.IsNullOrWhiteSpace(dto.Name))
                return BadRequest("Name is required");

            if (string.IsNullOrWhiteSpace(dto.Email) && string.IsNullOrWhiteSpace(dto.Phone))
                return BadRequest("Email or phone is required");

            if (string.IsNullOrWhiteSpace(dto.Password))
                return BadRequest("Password is required");

            // Vérification email/phone dans Users
            if (!string.IsNullOrWhiteSpace(dto.Email) &&
                await _db.Users.AnyAsync(u => u.Email == dto.Email))
                return BadRequest("Email already exists");

            if (!string.IsNullOrWhiteSpace(dto.Phone) &&
                await _db.Users.AnyAsync(u => u.Phone == dto.Phone))
                return BadRequest("Phone already exists");

            // Admin
            var admin = new ElearningAPI.Models.Admin
            {
                Name = dto.Name,
                Email = dto.Email,
                Phone = dto.Phone,
                PasswordHash = PasswordHasher.Hash(dto.Password),
                Role = "Admin"
            };

            _db.Admins.Add(admin);
            await _db.SaveChangesAsync();

            // User (login + JWT)
            var user = new User
            {
                Id = admin.Id,
                Name = dto.Name,
                Email = dto.Email,
                Phone = dto.Phone,
                PasswordHash = admin.PasswordHash,
                Role = "Admin",
                UserType = "Admin",
                CreatedAt = DateTime.UtcNow
            };

            _db.Users.Add(user);
            await _db.SaveChangesAsync();

            return Ok(new
            {
                message = "Admin created successfully",
                userId = admin.Id,
                name = dto.Name,
                email = dto.Email,
                phone = dto.Phone,
                userType = "Admin",
                role = "Admin",
                code = 201
            });
        }


        // ---------------- SIGNUP TEACHER ----------------
        public class TeacherSignupDto
        {
            public string Name { get; set; } = "";
            public string? Email { get; set; }
            public string? Phone { get; set; }
            public string Password { get; set; } = "";
        }

        /// <summary>
        /// Inscription d'un enseignant. Un enseignant ne voit que les élèves qui rejoignent sa classe avec son code,
        /// et seulement leurs résultats aux devoirs qu'il attribue.
        /// </summary>
        [HttpPost("signup-teacher")]
        public async Task<IActionResult> SignupTeacher(TeacherSignupDto dto)
        {
            if (dto == null || string.IsNullOrWhiteSpace(dto.Name)) return BadRequest("Name is required");
            var name = dto.Name.Trim();
            if (name.Length > 150) return BadRequest("Name is too long");
            var email = string.IsNullOrWhiteSpace(dto.Email) ? null : dto.Email.Trim();
            var phone = string.IsNullOrWhiteSpace(dto.Phone) ? null : dto.Phone.Trim();
            if (email == null && phone == null) return BadRequest("Email or phone is required");
            if (email != null && !email.Contains('@')) return BadRequest("Invalid email");
            if (string.IsNullOrEmpty(dto.Password) || dto.Password.Length < 8) return BadRequest("Password must have at least 8 characters");

            if (email != null && await _db.Users.AnyAsync(u => u.Email == email)) return BadRequest("Email already exists");
            if (phone != null && await _db.Users.AnyAsync(u => u.Phone == phone)) return BadRequest("Phone already exists");

            var user = new User
            {
                Id = Guid.NewGuid(), Name = name, Email = email, Phone = phone,
                PasswordHash = PasswordHasher.Hash(dto.Password),
                Role = "Teacher", UserType = "Teacher", CreatedAt = DateTime.UtcNow,
            };
            _db.Users.Add(user);
            await _db.SaveChangesAsync();
            return Ok(new { message = "Teacher created successfully", userId = user.Id, role = "Teacher", code = 201 });
        }

        // ---------------- LOGIN ----------------
        [HttpPost("login")]
        public async Task<IActionResult> Login(LoginDto dto)
        {
            if (dto == null)
                return BadRequest("Invalid request");

            if (string.IsNullOrWhiteSpace(dto.Email) && string.IsNullOrWhiteSpace(dto.Phone))
                return BadRequest("email or phone is required");

            if (string.IsNullOrWhiteSpace(dto.Password))
                return BadRequest("Password is required");

            User? user = null;

            // Recherche par email
            if (!string.IsNullOrWhiteSpace(dto.Email))
                user = await _db.Users.FirstOrDefaultAsync(u => u.Email == dto.Email);

            // Recherche par téléphone
            if (user == null && !string.IsNullOrWhiteSpace(dto.Phone))
                user = await _db.Users.FirstOrDefaultAsync(u => u.Phone == dto.Phone);

            if (user == null)
                return Unauthorized("Invalid credentials");

            // Vérification du mot de passe
            if (!PasswordHasher.Verify(user.PasswordHash, dto.Password))
                return Unauthorized("Invalid password");

            // Un compte désactivé par un administrateur ne peut pas se connecter
            if (!user.IsActive)
                return StatusCode(StatusCodes.Status403Forbidden, "Account disabled");

            // Migration transparente des anciens hachages SHA-256 non salés
            if (PasswordHasher.NeedsRehash(user.PasswordHash))
                await SetPasswordHashAsync(user, PasswordHasher.Hash(dto.Password));

            // Mise à jour de la dernière connexion
            user.LastConnectedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();

            // Génération des tokens
            var accessToken = JwtHelper.GenerateAccessToken(user, _config);
            var refreshToken = JwtHelper.GenerateRefreshToken();

            // Sauvegarder le refresh token
            var refresh = new RefreshToken
            {
                UserId = user.Id,
                Token = refreshToken,
                ExpiresAt = DateTime.UtcNow.AddDays(7),
                CreatedAt = DateTime.UtcNow
            };

            _db.RefreshTokens.Add(refresh);
            await _db.SaveChangesAsync();

            // -------------------------
            //   LOGIN STUDENT
            // -------------------------
            if (user.UserType == "Student")
            {
                var student = await _db.Students.FirstOrDefaultAsync(s => s.Id == user.Id);

                if (student == null)
                    return NotFound("Student profile not found");

                if (!student.IsActive)
                    return StatusCode(StatusCodes.Status403Forbidden, "Account disabled");

                return Ok(new
                {
                    message = "Login successful",
                    token = accessToken,
                    refreshToken = refreshToken,
                    role = user.Role,
                    userType = user.UserType,
                    userId = user.Id,
                    expiresIn = 3600,
                    mustChangePassword = user.MustChangePassword,

                    // Infos Student
                    name = student.Name,
                    email = student.Email,
                    phone = student.Phone,
                    country = student.Country,
                    city = student.City,
                    schoolName = student.SchoolName,
                    className = student.ClassName,
                    levelId = student.LevelId,
                    serieId = student.SerieId
                });
            }

            // -------------------------
            //   LOGIN ADMIN
            // -------------------------
            return Ok(new
            {
                message = "Login successful",
                token = accessToken,
                refreshToken = refreshToken,
                role = user.Role,
                userType = user.UserType,
                userId = user.Id,
                expiresIn = 3600,

                mustChangePassword = user.MustChangePassword,

                // Infos Admin
                name = user.Name,
                email = user.Email,
                phone = user.Phone
            });
        }


        // ---------------- REFRESH TOKEN ----------------
        [HttpPost("refresh-token")]
        public async Task<IActionResult> RefreshToken(RefreshTokenRequestDto dto)
        {
            if (dto == null || string.IsNullOrWhiteSpace(dto.RefreshToken))
                return BadRequest("Invalid request");

            var stored = await _db.RefreshTokens
                .Include(r => r.User)
                .FirstOrDefaultAsync(r => r.Token == dto.RefreshToken && r.RevokedAt == null);

            if (stored == null)
                return Unauthorized("Invalid refresh token");

            if (stored.ExpiresAt < DateTime.UtcNow)
                return Unauthorized("Refresh token expired");

            var user = stored.User;

            if (!user.IsActive)
                return StatusCode(StatusCodes.Status403Forbidden, "Account disabled");

            var newAccessToken = JwtHelper.GenerateAccessToken(user, _config);
            var newRefreshToken = JwtHelper.GenerateRefreshToken();

            stored.RevokedAt = DateTime.UtcNow;

            var newRefresh = new RefreshToken
            {
                UserId = user.Id,
                Token = newRefreshToken,
                ExpiresAt = DateTime.UtcNow.AddDays(7),
                CreatedAt = DateTime.UtcNow
            };

            _db.RefreshTokens.Add(newRefresh);
            await _db.SaveChangesAsync();

            return Ok(new
            {
                token = newAccessToken,
                refreshToken = newRefreshToken,
                role = user.Role,
                userType = user.UserType,
                userId = user.Id,
                expiresIn = 3600
            });
        }

        // ---------------- LOGOUT ----------------
        public class ChangePasswordDto { public string CurrentPassword { get; set; } = ""; public string NewPassword { get; set; } = ""; }

        // ---------------- CHANGER SON MOT DE PASSE (connecté) ----------------
        [HttpPost("change-password")]
        [Microsoft.AspNetCore.Authorization.Authorize]
        [EnableRateLimiting("auth")]
        public async Task<IActionResult> ChangePassword(ChangePasswordDto dto)
        {
            var raw = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (!Guid.TryParse(raw, out var uid)) return Unauthorized();
            var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == uid);
            if (user == null) return Unauthorized();
            if (!PasswordHasher.Verify(user.PasswordHash, dto.CurrentPassword ?? "")) return BadRequest("Mot de passe actuel incorrect.");
            if ((dto.NewPassword ?? "").Length < 8) return BadRequest("Le nouveau mot de passe doit contenir au moins 8 caractères.");
            if (dto.NewPassword == dto.CurrentPassword) return BadRequest("Choisis un mot de passe différent de l'actuel.");
            await SetPasswordHashAsync(user, PasswordHasher.Hash(dto.NewPassword!));
            user.MustChangePassword = false;
            await _db.SaveChangesAsync();
            return Ok(new { message = "Mot de passe modifié." });
        }

        [HttpPost("logout")]
        public async Task<IActionResult> Logout(RefreshTokenRequestDto dto)
        {
            if (dto == null || string.IsNullOrWhiteSpace(dto.RefreshToken))
                return BadRequest("Refresh token is required");

            var stored = await _db.RefreshTokens
                .FirstOrDefaultAsync(r => r.Token == dto.RefreshToken && r.RevokedAt == null);

            if (stored == null)
                return Unauthorized("Invalid or already revoked refresh token");

            // Invalid the refresh token
            stored.RevokedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();

            return Ok(new
            {
                message = "Logout successful. Token revoked.",
                code = 200
            });
        }


        [HttpPost("forgot-password")]
        public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.Email))
                return BadRequest("Email is required.");

            // Récupérer l'utilisateur
            var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == dto.Email);

            // Réponse générique (sécurité OWASP)
            if (user == null)
                return Ok(new { message = "If an account exists, an OTP has been sent." });

            // Vérifier que l'email de l'utilisateur est valide
            if (string.IsNullOrWhiteSpace(user.Email))
                return BadRequest("User email is invalid.");

            // Générer OTP (6 chiffres)
            await InvalidatePendingOtpsAsync(user.Id);

            var otp = GenerateOtp();
            var otpHash = PasswordHasher.HashOtp(otp);

            var resetOtp = new PasswordResetOtp
            {
                Id = Guid.NewGuid(),
                UserId = user.Id,
                OtpHash = otpHash,
                ExpiresAt = DateTime.UtcNow.AddMinutes(_otpExpirationMinutes),
                Used = false,
                CreatedAt = DateTime.UtcNow
            };

            _db.PasswordResetOtps.Add(resetOtp);
            await _db.SaveChangesAsync();

            var body = $@"
            <p>Bonjour,</p>
            <p>Votre code OTP pour réinitialiser votre mot de passe est :</p>
            <h2>{otp}</h2>
            <p>Ce code expire dans <strong>10 minutes</strong>.</p>
            <p>Si vous n'êtes pas à l'origine de cette demande, ignorez cet email.</p>
            <p>Cordialement,</p>
            <p>Smart Learn App</p>
            ";  

            await _emailService.SendAsync(user.Email, "Password Reset OTP", body);

            return Ok(new { message = "If an account exists, an OTP has been sent." });
        }


        [HttpPost("verify-otp")]
        public async Task<IActionResult> VerifyOtp([FromBody] VerifyOtpDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.Otp))
                return BadRequest("OTP is required.");

            var otpEntry = await FindOtpAsync(dto.Otp, dto.Email);

            if (otpEntry == null)
                return BadRequest("Invalid OTP.");

            var now = DateTime.UtcNow;

            // Vérifier expiration
            if (otpEntry.ExpiresAt < now)
                return BadRequest($"OTP expired. Validity was {_otpExpirationMinutes} minutes.");

            if (otpEntry.Used)
                return BadRequest("OTP already used.");

            // Calcul du temps restant
            var remaining = otpEntry.ExpiresAt - now;
            var remainingSeconds = (int)remaining.TotalSeconds;

            return Ok(new
            {
                message = "OTP valid. You may now reset your password.",
                expiresInSeconds = remainingSeconds,
                expiresInMinutes = remainingSeconds / 60
            });
        }


        [HttpPost("reset-password")]
        public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.Otp))
                return BadRequest("OTP is required.");

            if (string.IsNullOrWhiteSpace(dto.NewPassword))
                return BadRequest("New password is required.");

            if (dto.NewPassword != dto.ConfirmPassword)
                return BadRequest("Passwords do not match.");

            var otpEntry = await FindOtpAsync(dto.Otp, dto.Email);

            if (otpEntry == null)
                return BadRequest("Invalid OTP.");

            var now = DateTime.UtcNow;

            // Vérifier expiration
            if (otpEntry.ExpiresAt < now)
                return BadRequest("OTP expired. Please request a new code.");

            // Vérifier si déjà utilisé
            if (otpEntry.Used)
                return BadRequest("OTP already used.");

            // Récupérer l'utilisateur
            var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == otpEntry.UserId);

            if (user == null)
                return BadRequest("User not found.");

            // Mettre à jour le mot de passe (Users + Students/Admins)
            await SetPasswordHashAsync(user, PasswordHasher.Hash(dto.NewPassword));

            // Invalider l'OTP et tous les autres codes en attente
            otpEntry.Used = true;
            await InvalidatePendingOtpsAsync(user.Id);

            // Déconnecter toutes les sessions existantes
            await RevokeRefreshTokensAsync(user.Id);

            await _db.SaveChangesAsync();

            return Ok(new { message = "Password reset successful." });
        }


        [HttpPost("resend-otp")]
        public async Task<IActionResult> ResendOtp([FromBody] ResendOtpDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.Email))
                return BadRequest("Email is required.");

            var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == dto.Email);

            // Réponse générique (sécurité OWASP)
            if (user == null)
                return Ok(new { message = "If an account exists, a new OTP has been sent." });

            // Générer un nouveau OTP
            await InvalidatePendingOtpsAsync(user.Id);

            var otp = GenerateOtp();
            var otpHash = PasswordHasher.HashOtp(otp);

            // Charger la durée depuis appsettings.json
            var expirationMinutes = _config.GetValue<int>("OtpSettings:ExpirationMinutes");

            var resetOtp = new PasswordResetOtp
            {
                Id = Guid.NewGuid(),
                UserId = user.Id,
                OtpHash = otpHash,
                ExpiresAt = DateTime.UtcNow.AddMinutes(expirationMinutes),
                Used = false,
                CreatedAt = DateTime.UtcNow
            };

            _db.PasswordResetOtps.Add(resetOtp);
            await _db.SaveChangesAsync();

            var body = $@"
            <p>Bonjour,</p>
            <p>Votre nouveau code OTP est :</p>
            <h2>{otp}</h2>
            <p>Ce code expire dans <strong>{expirationMinutes} minutes</strong>.</p>
            ";

            if (string.IsNullOrWhiteSpace(user.Email))
                return BadRequest("User email is invalid.");

            await _emailService.SendAsync(user.Email, "New Password Reset OTP", body);

            return Ok(new { message = "If an account exists, a new OTP has been sent." });
        }

        // ---------------- HELPERS ----------------

        private static string GenerateOtp() =>
            RandomNumberGenerator.GetInt32(100000, 1000000).ToString();

        private async Task<PasswordResetOtp?> FindOtpAsync(string otp, string? email)
        {
            var hash = PasswordHasher.HashOtp(otp.Trim());
            var query = _db.PasswordResetOtps.Where(o => o.OtpHash == hash && !o.Used);

            // Si l'application envoie l'email, le code est limité à ce compte
            if (!string.IsNullOrWhiteSpace(email))
            {
                var userId = await _db.Users
                    .Where(u => u.Email == email)
                    .Select(u => (Guid?)u.Id)
                    .FirstOrDefaultAsync();

                if (userId == null)
                    return null;

                query = query.Where(o => o.UserId == userId.Value);
            }

            return await query
                .OrderByDescending(o => o.CreatedAt)
                .FirstOrDefaultAsync();
        }

        private async Task InvalidatePendingOtpsAsync(Guid userId)
        {
            var pending = await _db.PasswordResetOtps
                .Where(o => o.UserId == userId && !o.Used)
                .ToListAsync();

            foreach (var o in pending)
                o.Used = true;
        }

        private async Task RevokeRefreshTokensAsync(Guid userId)
        {
            var now = DateTime.UtcNow;
            var tokens = await _db.RefreshTokens
                .Where(r => r.UserId == userId && r.RevokedAt == null)
                .ToListAsync();

            foreach (var t in tokens)
                t.RevokedAt = now;
        }

        private async Task SetPasswordHashAsync(User user, string hash)
        {
            user.PasswordHash = hash;

            var student = await _db.Students.FirstOrDefaultAsync(s => s.Id == user.Id);
            if (student != null)
                student.PasswordHash = hash;

            var admin = await _db.Admins.FirstOrDefaultAsync(a => a.Id == user.Id);
            if (admin != null)
                admin.PasswordHash = hash;
        }
    }
}
