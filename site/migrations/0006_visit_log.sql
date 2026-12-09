-- Heure de chaque nouvelle visite (un visiteur par jour) : un simple horodatage, aucun identifiant, aucune page, aucune adresse IP.
CREATE TABLE pv_visit_log (ts INTEGER NOT NULL);
CREATE INDEX pv_visit_log_ts ON pv_visit_log(ts);
