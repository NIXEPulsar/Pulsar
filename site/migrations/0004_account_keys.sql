-- Copie chiffrée (AES-GCM) de la clé, uniquement pour les licences rattachées à un compte : le propriétaire peut la réafficher une fois connecté.
ALTER TABLE licenses ADD COLUMN key_acct TEXT;
