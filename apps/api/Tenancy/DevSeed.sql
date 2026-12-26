-- Development seed data. This file is never applied by a migration: DevSeedRunner
-- runs it at startup and only when BDAEY_SEED_DEV=1 in the Development environment.
-- Fixed ids, so a reseed touches the same two tenants instead of adding new ones.

INSERT INTO tenants (id, name, status) VALUES
  ('11111111-1111-1111-1111-111111111111', 'Acme', 'active'),
  ('22222222-2222-2222-2222-222222222222', 'Globex', 'active')
ON CONFLICT (id) DO NOTHING;

INSERT INTO domains (host, tenant_id) VALUES
  ('acme.localhost', '11111111-1111-1111-1111-111111111111'),
  ('globex.localhost', '22222222-2222-2222-2222-222222222222')
ON CONFLICT (host) DO NOTHING;
