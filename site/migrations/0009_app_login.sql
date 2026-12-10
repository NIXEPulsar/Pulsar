-- Connexion de l'application de bureau via Google/Discord : le navigateur dépose ici l'utilisateur authentifié,
-- l'application (qui connaît le code secret) vient le réclamer une seule fois dans les 10 minutes.
CREATE TABLE app_logins (
  code_hash TEXT PRIMARY KEY,      -- SHA-256 du code généré par l'application (jamais le code lui-même)
  user_id TEXT NOT NULL REFERENCES users(id) ON DELETE CASCADE,
  expires INTEGER NOT NULL
);
