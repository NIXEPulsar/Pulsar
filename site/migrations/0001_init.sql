-- PULSAR : base de licences, commandes et publications (Cloudflare D1 / SQLite).
CREATE TABLE licenses (
  id TEXT PRIMARY KEY,
  key_hash TEXT NOT NULL UNIQUE,          -- HMAC-SHA256 de la clé : la clé n'est jamais stockée en clair
  key_hint TEXT NOT NULL,                 -- 4 derniers caractères, pour le support
  key_enc TEXT,                           -- clé chiffrée (AES-GCM), conservée 24 h pour l'affichage après achat
  key_enc_expires INTEGER,
  email TEXT NOT NULL,
  status TEXT NOT NULL DEFAULT 'active',  -- active | revoked
  max_activations INTEGER NOT NULL DEFAULT 3,
  order_id TEXT,
  source TEXT NOT NULL DEFAULT 'stripe',  -- stripe | manual
  created_at INTEGER NOT NULL,
  revoked_at INTEGER,
  revoke_reason TEXT
);
CREATE INDEX idx_licenses_email ON licenses(email);

CREATE TABLE activations (
  id TEXT PRIMARY KEY,
  license_id TEXT NOT NULL REFERENCES licenses(id) ON DELETE CASCADE,
  machine_hash TEXT NOT NULL,
  machine_name TEXT,
  app_version TEXT,
  first_seen INTEGER NOT NULL,
  last_seen INTEGER NOT NULL,
  UNIQUE (license_id, machine_hash)
);

CREATE TABLE orders (
  id TEXT PRIMARY KEY,                    -- identifiant de session Stripe Checkout
  payment_intent TEXT,
  email TEXT NOT NULL,
  amount INTEGER NOT NULL,                -- en centimes
  currency TEXT NOT NULL,
  country TEXT,
  status TEXT NOT NULL DEFAULT 'paid',    -- paid | refunded | disputed
  license_id TEXT,
  created_at INTEGER NOT NULL
);
CREATE INDEX idx_orders_pi ON orders(payment_intent);

CREATE TABLE releases (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  version TEXT NOT NULL,
  download_url TEXT NOT NULL,
  size_bytes INTEGER,
  sha256 TEXT,
  notes TEXT,
  min_windows TEXT,
  is_current INTEGER NOT NULL DEFAULT 0,
  published_at INTEGER NOT NULL
);

CREATE TABLE settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
CREATE TABLE rate_limits (k TEXT PRIMARY KEY, window INTEGER NOT NULL, count INTEGER NOT NULL);
CREATE TABLE recover_tokens (token_hash TEXT PRIMARY KEY, license_id TEXT NOT NULL, expires INTEGER NOT NULL, used INTEGER NOT NULL DEFAULT 0);
CREATE TABLE webhook_events (id TEXT PRIMARY KEY, received_at INTEGER NOT NULL);
CREATE TABLE audit_log (id INTEGER PRIMARY KEY AUTOINCREMENT, at INTEGER NOT NULL, actor TEXT NOT NULL, action TEXT NOT NULL, detail TEXT);
