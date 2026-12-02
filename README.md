# ElearningAPI

API ASP.NET Core 8 de l'application Smart Learn : comptes élèves et administrateurs,
quiz par niveau et matière, épreuves PDF corrigées ou non.

## Configuration

Aucun secret n'est stocké dans le dépôt. Les valeurs vides de `appsettings.json`
doivent être fournies par des variables d'environnement ou un fichier `.env`
(voir `.env.example`) :

| Variable | Rôle |
|---|---|
| `Jwt__Secret` | Clé de signature des jetons (32 caractères minimum, sinon l'API refuse de démarrer) |
| `EmailSettings__Username` / `EmailSettings__Password` | Compte SMTP pour l'envoi des codes OTP |
| `ConnectionStrings__DefaultConnection` | Base SQL Server en production (SQLite `elearning.db` en développement) |
| `RateLimiting__AuthPermitPerMinute` | Requêtes autorisées par minute et par IP sur `/api/Auth/*` (20 par défaut) |

> **Avant de déployer cette version**, définir ces variables sur le serveur
> (par exemple `EnvironmentFile=/etc/elearning-api.env` dans le service systemd
> `elearning-api`). Sans `Jwt__Secret`, l'API ne démarre pas.

## Développement local

```bash
cp .env.example .env              # puis remplir les valeurs
dotnet tool install --global dotnet-ef
dotnet ef database update         # crée elearning.db à partir des migrations
ASPNETCORE_ENVIRONMENT=Development dotnet run
```

La base `elearning.db` n'est plus versionnée : chaque développeur crée la sienne.

## Comptes administrateurs

`POST /api/Auth/signup-admin` ne fonctionne sans authentification que tant
qu'aucun administrateur n'existe (création du premier compte). Ensuite, il faut
être connecté en tant qu'administrateur pour en créer d'autres.

## Réinitialisation du mot de passe

`verify-otp` et `reset-password` acceptent un champ optionnel `email`. Il est
recommandé que l'application mobile l'envoie : le code est alors vérifié pour ce
compte uniquement.
