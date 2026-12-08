-- Comptes clients : e-mail + mot de passe, ou connexion Google / Discord.
CREATE TABLE users (
  id TEXT PRIMARY KEY,
  email TEXT NOT NULL UNIQUE,
  email_verified INTEGER NOT NULL DEFAULT 0,   -- 1 seulement si Google/Discord ont confirmé l'adresse
  name TEXT,
  password_hash TEXT,                          -- pbkdf2$itérations$sel$hash ; NULL pour un compte Google/Discord seul
  created_at INTEGER NOT NULL
);
CREATE TABLE identities (
  provider TEXT NOT NULL,                      -- google | discord
  provider_id TEXT NOT NULL,
  user_id TEXT NOT NULL REFERENCES users(id) ON DELETE CASCADE,
  PRIMARY KEY (provider, provider_id)
);
CREATE TABLE sessions (
  token_hash TEXT PRIMARY KEY,                 -- SHA-256 du cookie : le jeton lui-même n'est jamais stocké
  user_id TEXT NOT NULL REFERENCES users(id) ON DELETE CASCADE,
  expires INTEGER NOT NULL
);
CREATE INDEX idx_sessions_user ON sessions(user_id);
ALTER TABLE licenses ADD COLUMN user_id TEXT;
CREATE INDEX idx_licenses_user ON licenses(user_id);
