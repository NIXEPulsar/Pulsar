-- Fréquentation du site, sans cookie ni adresse IP conservée : compteurs agrégés par jour et par page.
CREATE TABLE pv_daily (day TEXT NOT NULL, path TEXT NOT NULL, views INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (day, path));
CREATE TABLE pv_uniques (day TEXT PRIMARY KEY, n INTEGER NOT NULL DEFAULT 0);
-- Empreintes du jour (sel qui change chaque jour, non réversibles) servant seulement à compter les visiteurs distincts ; effacées sous 2 jours.
CREATE TABLE pv_seen (day TEXT NOT NULL, h TEXT NOT NULL, PRIMARY KEY (day, h));
