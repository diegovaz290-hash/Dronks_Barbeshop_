-- Banco já existente: adiciona nome/logotipo da barbearia. Faça backup antes.
CREATE TABLE IF NOT EXISTS "ShopSettings" (
  "Id" integer PRIMARY KEY,
  "Name" varchar(100) NOT NULL DEFAULT 'Dronks Barbeshop',
  "Tagline" varchar(200) NOT NULL DEFAULT '',
  "LogoUrl" text NOT NULL DEFAULT '');
INSERT INTO "ShopSettings" ("Id") VALUES (1) ON CONFLICT DO NOTHING;
