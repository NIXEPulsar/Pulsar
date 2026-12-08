-- Deux fichiers : la Démo (publique) et Premium (installateur à activer avec une licence).
ALTER TABLE releases ADD COLUMN edition TEXT NOT NULL DEFAULT 'demo';
