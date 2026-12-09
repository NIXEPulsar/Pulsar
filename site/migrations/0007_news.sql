-- Annonces écrites depuis l'administration (page « Nouveautés »). Les mises à jour de l'app, elles, viennent des versions publiées.
CREATE TABLE IF NOT EXISTS news (
  id           INTEGER PRIMARY KEY AUTOINCREMENT,
  title        TEXT NOT NULL,
  body         TEXT NOT NULL DEFAULT '',
  published_at INTEGER NOT NULL,
  visible      INTEGER NOT NULL DEFAULT 1
);
CREATE INDEX IF NOT EXISTS news_date ON news(published_at DESC);
