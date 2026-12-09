-- Clics sur « Télécharger » par jour : un simple compteur, aucune adresse IP ni identifiant.
CREATE TABLE IF NOT EXISTS dl_daily (
  day TEXT PRIMARY KEY,
  n   INTEGER NOT NULL DEFAULT 0
);
