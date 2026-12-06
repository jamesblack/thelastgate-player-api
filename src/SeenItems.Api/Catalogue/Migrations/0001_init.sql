CREATE TABLE items (
  server       TEXT NOT NULL,
  key          CHAR(64) NOT NULL CHECK (key ~ '^[0-9a-f]{64}$'),
  name         TEXT NOT NULL CHECK (char_length(name) BETWEEN 1 AND 39),
  stats_known  BOOLEAN NOT NULL,
  description  TEXT NOT NULL,
  effects      JSONB NOT NULL,
  other_lines  JSONB NOT NULL,
  can_be       JSONB NOT NULL,
  first_seen   TIMESTAMPTZ NOT NULL,
  last_seen    TIMESTAMPTZ NOT NULL,
  sprite       INTEGER NULL CHECK (sprite IS NULL OR (sprite >= 0 AND sprite < 133072)),
  prefix       TEXT NOT NULL,
  base_name    TEXT NOT NULL,
  suffix       TEXT NOT NULL,
  prefix_order INTEGER NOT NULL,
  suffix_order INTEGER NOT NULL,
  sprite_seen  TIMESTAMPTZ NULL,         -- lastSeen of the sighting the sprite came from
  PRIMARY KEY (server, key),
  CHECK (first_seen <= last_seen),
  CHECK ((sprite IS NULL) = (sprite_seen IS NULL))
);
CREATE INDEX items_by_name ON items (server, name);

CREATE TABLE item_stats (
  server     TEXT NOT NULL,
  key        CHAR(64) NOT NULL CHECK (key ~ '^[0-9a-f]{64}$'),
  position   SMALLINT NOT NULL,
  name       TEXT NOT NULL CHECK (char_length(name) <= 500),
  kind       TEXT NOT NULL CHECK (kind IN ('Plain', 'Percent', 'Soulstone', 'Regen', 'Duration', 'Single', 'Rank')),
  passive    INTEGER NOT NULL,
  active     INTEGER NOT NULL,
  required   INTEGER NULL,
  rank_name  TEXT NOT NULL,
  PRIMARY KEY (server, key, position),
  FOREIGN KEY (server, key) REFERENCES items (server, key) ON DELETE CASCADE
);
CREATE INDEX item_stats_by_stat ON item_stats (server, name, passive);

CREATE TABLE name_blessings (
  server  TEXT NOT NULL,
  name    TEXT NOT NULL CHECK (char_length(name) BETWEEN 1 AND 39),
  god     TEXT NOT NULL CHECK (god IN ('Gorn', 'Kwai', 'Osiris', 'Purple One', 'Skua')),
  PRIMARY KEY (server, name, god)
);
