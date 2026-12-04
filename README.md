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

## Routes ajoutées pour la PWA (phase 1)

| Route | Accès | Rôle |
|---|---|---|
| `GET /api/Epreuve` | public | Catalogue filtrable (`levelId`, `subjectId`, `corrected`, `year`, `search`). Le lien PDF des corrigés n'est pas exposé. |
| `POST /api/Epreuve/{id}/open` | public | Ouvre une épreuve : quota invité sur les corrigés, historique pour les comptes connectés. |
| `GET /api/Quiz/catalog` | public | Quiz actifs avec matière, niveau et nombre de questions. |
| `POST /api/Quiz/finish` | public | Renvoie aussi `corrections` (corrigé détaillé) et `scoreId`. |
| `GET /api/Score/{id}` | élève propriétaire / admin | Résultat avec corrigé détaillé. |
| `GET/POST/DELETE /api/Favorites` | connecté | Favoris (épreuves et quiz). |
| `GET /api/History` | connecté | Épreuves consultées et quiz passés. |
| `GET /api/Stats/public`, `/me`, `/admin` | public / connecté / admin | Chiffres des tableaux de bord. |

Quotas du mode invité (par adresse IP), réglables avec `GuestLimits__CorrectedEpreuves` et
`GuestLimits__CorrectedQuizzes` (5 par défaut, conformément aux spécifications de la phase 1).
Les épreuves non corrigées restent en accès libre. Au-delà du quota, l'API répond `403` avec
`{ "code": "GUEST_LIMIT" }`.

`Database__MigrateOnStartup=true` applique les migrations au démarrage (sinon `dotnet ef database update`).

## Types de questions (phase 4)

`Question.Type` : `0` QCM, `1` Vrai/Faux, `2` plusieurs bonnes réponses, `3` numérique.

| Type | `Options` | `CorrectAnswer` | Réponse de l'élève |
|---|---|---|---|
| QCM (0) | 2 à 6 propositions | le texte de la bonne proposition | le texte de la proposition choisie |
| Vrai/Faux (1) | `Vrai`, `Faux` (forcées) | `Vrai` ou `Faux` | `Vrai` ou `Faux` |
| Plusieurs réponses (2) | 3 à 8 propositions | tableau JSON des bonnes propositions | tableau JSON des propositions cochées (il faut cocher exactement les bonnes) |
| Numérique (3) | vide | le nombre (`19.6`) | `19,6`, `19.6` ou `19,6 m/s` (virgule acceptée, unité facultative mais vérifiée si saisie) |

Champs facultatifs : `ImageUrl` (schéma, téléversé via `POST /api/admin/quiz/question-image`, stocké dans
`Uploads/QuestionImages`), `Unit` et `Tolerance` (écart absolu accepté) pour les questions numériques.
Création, modification et import (`/api/admin/quiz/import`, champs `type`, `unit`, `tolerance`, `imageUrl`)
passent par `QuestionRules`, qui valide et normalise ; un champ invalide renvoie `400` avec un message.

## Chapitres et fiches de cours (phase 4)

Un **chapitre** appartient à un couple (niveau, matière) ; son nom est unique dans ce couple. Il regroupe des
**fiches de cours** (texte « markdown léger » + LaTeX, `**gras**`, `*italique*`) et des quiz (un quiz a au plus
un chapitre, `ChapterId`, qui doit être du même niveau et de la même matière).

| Route | Rôle |
|---|---|
| `GET /api/chapters?levelId=&subjectId=` | Chapitres visibles (selon la filière de l'élève), avec nombre de fiches/quiz et progression |
| `GET /api/chapters/{id}` | Détail : fiches et quiz du chapitre |
| `GET /api/lessons/{id}` | Une fiche (précédente/suivante) |
| `GET/POST/PUT/DELETE /api/admin/chapters…` | CRUD admin des chapitres et fiches, `reorder` |
| `POST /api/admin/chapters/import` | Import idempotent (niveau/matière par nom) : l'existant n'est jamais modifié |

Progression d'un chapitre = questions dont la dernière tentative est juste / questions des quiz actifs du chapitre.
`POST /api/admin/quiz/import` accepte un champ `chapter` (nom) : le chapitre est créé s'il manque et les quiz déjà
présents y sont rattachés. Supprimer un niveau ou une matière supprime ses chapitres ; supprimer un chapitre
détache ses quiz (ils sont conservés).

## Séries (phase 4)

Une classe (niveau) peut avoir plusieurs **séries** : `A4`, `C`, `D`… (modèle `Serie`, `Models/School/Serie.cs`).

- **Élève** : `SerieId` choisi à l'inscription (`signup-student`) ou via `PUT /api/Profile/filiere { levelId, serieId }`.
  Obligatoire si la classe a des séries, refusé sinon. Un élève qui n'a pas encore de série (compte antérieur) voit
  `serieRequired: true` dans son profil et dans `GET /api/Access/…` : l'appli lui demande d'en choisir une.
- **Contenus** : `SerieId` facultatif sur les quiz, épreuves et chapitres (même classe obligatoirement). Sans série,
  le contenu est commun à toute la classe. Un élève avec série ne voit, dans sa classe, que sa série et le commun ;
  l'accès direct à une autre série répond 403 `SERIE_LOCKED`. Invités, admins et autres classes : pas de restriction.
- **Abonnement** : inchangé, il reste par classe (un abonné à « Terminale » a accès à toutes ses séries autorisées).
- **Routes** : `GET /api/series?levelId=`, `GET /api/levels` (champ `series`), admin : `GET/POST /api/admin/series`,
  `PUT/DELETE /api/admin/series/{id}`, `POST /api/admin/series/import` (idempotent, classe par son nom).
  Supprimer une série rend ses contenus communs et remet ses élèves « sans série ».
- **Imports** : `quiz/import` et `chapters/import` acceptent `serie` (nom d'une série existante de la classe).
  Un chapitre est unique par (classe, matière, série, nom).

## Examens blancs (phase 4)

Un **examen blanc** (`MockExam`) est rattaché à une classe (et facultativement à une série) et type `BEPC`, `Probatoire`,
`Baccalauréat` ou `Autre`. Il se compose d'**une épreuve par matière** : chaque épreuve est un quiz existant de la classe,
avec son **coefficient**. L'élève compose matière par matière (chrono du quiz) ; chaque matière est notée **sur 20**
(`pourcentage / 5`) et la **moyenne générale** est la moyenne pondérée `Σ(note × coef) / Σ coef`. Une matière non composée
compte 0 ; l'élève est « admis » si la moyenne atteint la barre de l'examen (`PassMark`, 10 par défaut), avec mention
(Passable ≥ 10, Assez bien ≥ 12, Bien ≥ 14, Très bien ≥ 16).

| Route | Rôle |
|---|---|
| `GET /api/exams?levelId=` | Examens visibles (classe/série de l'élève), avec la meilleure moyenne de l'élève |
| `GET /api/exams/{id}` | Épreuves, coefficients, durée totale, compositions de l'élève |
| `POST /api/exams/{id}/start` | Ouvre une composition (reprend celle en cours) |
| `POST /api/Quiz/finish` + `examAttemptId` | Rattache la note de la matière à la composition (mode examen uniquement) |
| `GET /api/exams/attempts/{id}` · `POST …/finish` | Résultat (moyenne provisoire puis définitive) · rendre la copie |
| `GET/POST/PUT/DELETE /api/admin/exams…` | CRUD admin ; `POST /api/admin/exams/import` (idempotent, quiz par titre) |

Règles : un quiz n'apparaît qu'une fois et une seule épreuve par matière ; les quiz doivent être de la classe de l'examen
(et de la série ou communs). Une fois des compositions enregistrées, seuls les coefficients peuvent changer. Les quiz
d'un examen suivent les règles d'accès habituelles (pack découverte : chaque épreuve consomme un quiz gratuit).
Supprimer un quiz le retire des examens ; supprimer un examen supprime ses compositions (pas les scores des quiz).

## Motivation et rappels (phase 5)

| Route | Rôle |
|---|---|
| `GET /api/badges` | Catalogue de 12 badges et date de déblocage (évalués après un quiz, un examen blanc ou à l'ouverture de la page). `POST /api/Quiz/finish` renvoie `newBadges`. |
| `GET /api/leaderboard?period=week\|all&scope=level\|serie` | Classement de la classe (ou de la série) : jusqu'à 10 points par quiz (meilleur score). Top 20 + rang de l'élève. Les élèves qui ont refusé d'apparaître sont masqués. |
| `GET /api/exam-events` | Prochaines dates d'examen de la classe (compte à rebours). CRUD admin : `/api/admin/exam-events`. Aucune date n'est préremplie. |
| `GET/PUT /api/preferences` | `remindersEnabled`, `showInLeaderboard` (activés par défaut). |
| `GET /api/push/key`, `POST /api/push/subscribe`, `POST /api/push/unsubscribe` | Web Push (VAPID). Les clés sont générées au premier appel et stockées en base (`AppSettings`) ; on peut les imposer avec `Push__PublicKey` / `Push__PrivateKey`, et `Push__Subject` (`mailto:…`). |

`ReminderService` (service d'arrière-plan) envoie « Tu n'as pas révisé depuis 3 jours » aux élèves inactifs (aucun quiz, réponse ni épreuve ouverte) : notification push, ou e-mail s'il n'a aucun appareil abonné. Au plus un rappel tous les 3 jours, jamais entre 20 h et 6 h UTC. Réglages : `Reminders__Enabled`, `Reminders__InactiveDays`, `Reminders__IntervalMinutes`, `Reminders__QuietStartHour`, `Reminders__QuietEndHour`.

## Contenus populaires, offre établissement, système anglophone (phase 6)

**Contenus populaires** — `GET /api/admin/stats/popular?days=30&top=10` : épreuves les plus consultées, quiz les plus joués (élèves inscrits uniquement) et fiches de cours les plus lues (table `ContentView`).

**Offre établissement** — `Institution` (code à 8 caractères, nombre de places, date de fin, classes couvertes). Admin : `api/admin/institutions` (CRUD, `regenerate-code`, `members`, retrait d'un élève). Élève : `GET api/institution/me`, `POST api/institution/join {code}`, `POST api/institution/leave`. Rejoindre crée un abonnement `source = "institution"` par classe couverte, valable jusqu'à la fin du contrat ; quitter ou fin de contrat le retire.

**Système anglophone (GCE)** — `Level.System` (`fr`/`en`). Types d'examen `GceOLevel` (Form 1–5) et `GceALevel` (Lower/Upper Sixth, détectés par le nom contenant « Sixth »). Pas de moyenne ni de coefficient : une note par matière, un examen est réussi avec au moins `MinPasses` matières réussies (4 en O Level, 2 en A Level par défaut). Barèmes **indicatifs, à confirmer** : O Level A≥75, B≥60, C≥50 (réussite A–C), D≥40, E≥30, U ; A Level A≥80, B≥70, C≥60, D≥50, E≥40 (réussite A–E), O≥30, F. Les quiz des classes anglophones renvoient `grade`. `Student.Language` (`fr`/`en`) via `PUT /api/preferences {language}` (rappels en anglais).

**Matières par série** — `SerieSubject` : une série peut déclarer ses matières (`subjectIds` à la création/modification, `subjects` dans l'import de séries). Sans matière déclarée, la série n'est pas restreinte. Les quiz/épreuves/chapitres/examens d'une série n'acceptent que ses matières ; `GET /api/subjects` ne renvoie à un élève que celles de sa série.

## Temps d'écran des quiz (phase 7)
`POST /api/Quiz/finish` accepte `timeUsedSeconds` et, par réponse, `seconds` (onglet visible uniquement, plafonné à 10 min par question) ; `POST /api/Quiz/answer` accepte `seconds`. Stockés dans `Score.TimeUsedSeconds` et `QuestionAttempt.Seconds` (anciens clients et anciens résultats : null). `GET /api/Score/{id}` renvoie `timeUsedSeconds` et `seconds` par question ; `GET /api/Quiz/mistakes` ajoute `lastSeconds` et `diagnosis` (`hasty` ≤ 5 s, `hard` ≥ 60 s) ; `GET /api/admin/stats/questions-review` signale les questions « piège » (≥ 60 % d'échec, médiane ≤ 10 s) et « difficiles » (≥ 60 %, médiane ≥ 45 s), en agrégé et jamais nominatif.

## Cohérence des données et espace établissement (phase 8)
**Cohérence** — `GET /api/admin/consistency` (admin) liste : matières « communes » dont tout le contenu est d'un seul sous-système (`POST …/classify-subjects`), corrigés sans sujet avec sujets candidats (`POST …/link-corrige {corrigeId, sujetId}`), contenus dont la matière est de l'autre sous-système, contenus hors des matières de leur série, élèves sans classe ou avec une série d'une autre classe (`POST …/fix-student-series`). Règles appliquées à l'écriture : une matière `fr`/`en` ne peut être rattachée (quiz, épreuve, chapitre, série) qu'à une classe du même sous-système. `GET /api/subjects` et `GET /api/Quiz/subjects` appliquent le même filtre (`AccessService.VisibleSubjectsAsync`). Un élève sans classe ni abonnement ne voit aucun contenu tant qu'il n'a pas choisi sa classe.

**Administrateurs d'établissement** — rôle `SchoolAdmin` (table `Users`, lien `InstitutionAdmin`). Créés par l'admin : `GET/POST/DELETE api/admin/institutions/{id}/admins` (nom, e-mail ou téléphone, mot de passe provisoire de 8 caractères minimum). Espace `api/school` (réservé au rôle, limité à SON établissement) : `me`, `overview?days=` (indicateurs, classes, matières, répartition, courbe hebdomadaire), `students?days=` (liste détaillée), `students/{id}?days=` (fiche : synthèse, matières, points faibles par chapitre, examens blancs, derniers quiz, temps par question), `students.csv` (export Excel). **Données nominatives** : à n'ouvrir qu'aux personnes de l'établissement concerné, avec l'accord des élèves/parents (mineurs).

## Révision espacée, faible débit (phase 9)
**Révision espacée** — `GET /api/Quiz/review/today?limit=10` (élève). Une question ratée au moins une fois revient à intervalles croissants selon sa « boîte » (nombre de bonnes réponses d'affilée) : 1, 2, 4, 8, 16, 32 jours ; une erreur la ramène à la boîte 0, 5 réussites d'affilée la retirent (« maîtrisée »). Réponse : `due`, `upcoming`, `mastered`, `nextDue` et les questions dues (avec `box`, `chapterId`, `chapterName`). Les réponses passent par `POST /api/Quiz/answer` (aucun état en plus : tout se déduit de `QuestionAttempt`). `GET /api/Quiz/mistakes` renvoie aussi le chapitre.

**Faible débit** — compression Brotli/gzip des réponses (`UseResponseCompression`) ; `Cache-Control` sur les images de questions (30 j, immutable) et les avatars (1 j).

## Plan de révision, comptes école, journal (phases 10–11)
**Plan de révision** — `GET /api/plan?date=AAAA-MM-JJ` (élève) : répartit les chapitres de la classe (chapitres faibles < 80 % d'abord, puis jamais travaillés) par semaine jusqu'à l'examen (prochain `ExamEvent` de la classe, ou `date`). Les dernières semaines sont réservées aux examens blancs. Avancement déduit des scores.

**Mot de passe provisoire** — `User.MustChangePassword` (comptes école créés par l'admin, élèves dont le mot de passe est réinitialisé par l'école). `POST /api/Auth/change-password {currentPassword,newPassword}` ; l'API `api/school` répond 403 `PASSWORD_CHANGE_REQUIRED` tant qu'il n'est pas changé.

**Espace école** (`api/school`) — `POST students/{id}/reset-password` (mot de passe provisoire affiché une fois), `POST students/{id}/suspend {suspended}`, `PUT students/{id}/consent {given,note}` + filtre `consent=given|missing`, `GET audit` (journal : consultations de fiches, exports, actions), `PUT digest {enabled}` / `POST digest/send-now` (récapitulatif hebdomadaire par e-mail le lundi, `SchoolDigestService`, réglages `SchoolDigest:Enabled`, `SchoolDigest:Hour`). Toutes ces actions sont limitées aux élèves de l'établissement et inscrites au journal.

**Parrainage** — `GET /api/Referral/me` renvoie `publicUrl` (réglage `App:PublicUrl`) pour construire le lien partagé ; sinon le PWA utilise `VITE_PUBLIC_URL` puis l'adresse courante.
