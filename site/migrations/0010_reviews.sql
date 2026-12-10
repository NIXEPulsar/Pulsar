-- Avis des utilisateurs (page « Avis » et accueil). Un seul avis par compte ; rien n'est public avant validation dans l'administration.
CREATE TABLE IF NOT EXISTS reviews (
  id         INTEGER PRIMARY KEY AUTOINCREMENT,
  user_id    INTEGER NOT NULL UNIQUE REFERENCES users(id) ON DELETE CASCADE,
  author     TEXT NOT NULL DEFAULT '',
  rating     INTEGER NOT NULL,
  body       TEXT NOT NULL,
  status     TEXT NOT NULL DEFAULT 'pending',
  created_at INTEGER NOT NULL,
  updated_at INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS reviews_status ON reviews(status, created_at DESC);
