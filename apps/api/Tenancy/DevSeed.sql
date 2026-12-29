-- Development seed data. This file is never applied by a migration: DevSeedRunner
-- runs it at startup and only when BDAEY_SEED_DEV=1 in the Development environment.
-- Fixed ids, so a reseed touches the same tenants instead of adding new ones.
-- Suspended Co is seeded so the 403 for a non-active tenant can be seen by hand:
-- Host: suspended.localhost.

INSERT INTO tenants (id, name, status) VALUES
  ('11111111-1111-1111-1111-111111111111', 'Acme', 'active'),
  ('22222222-2222-2222-2222-222222222222', 'Globex', 'active'),
  ('33333333-3333-3333-3333-333333333333', 'Suspended Co', 'suspended')
ON CONFLICT (id) DO NOTHING;

INSERT INTO domains (host, tenant_id) VALUES
  ('acme.localhost', '11111111-1111-1111-1111-111111111111'),
  ('globex.localhost', '22222222-2222-2222-2222-222222222222'),
  ('suspended.localhost', '33333333-3333-3333-3333-333333333333')
ON CONFLICT (host) DO NOTHING;

-- What each dev shop has paid for. The gate reads entitlements, so a fresh stack's modules come
-- from here rather than from a grant made by hand in the platform panel.
--
-- Acme is a shop that has paid once: the base subscription, the two included offline branches,
-- and the three modules it sells through. The Facebook module is deliberately NOT granted, so
-- the lock can be exercised locally: its routes answer service_disabled until the platform
-- grants it, exactly as they would for a real shop that has not bought it.
--
-- Globex is a shop that has paid the base and nothing else, so the other half of the model is
-- visible on a fresh stack: a shop whose modules were never granted, rather than a shop that
-- lost them.
DO $$
DECLARE t uuid;
BEGIN
  FOR t IN SELECT id FROM tenants LOOP
    PERFORM set_config('app.tenant_id', t::text, true);

    INSERT INTO entitlements (tenant_id, service_code, quantity, state)
    VALUES (t, 'base', 1, 'granted'), (t, 'branches', 2, 'granted')
    ON CONFLICT (tenant_id, service_code) DO NOTHING;

    IF t = '11111111-1111-1111-1111-111111111111'::uuid THEN
      INSERT INTO entitlements (tenant_id, service_code, quantity, state)
      VALUES (t, 'catalog', 1, 'granted'), (t, 'inventory', 1, 'granted'), (t, 'storefront', 1, 'granted')
      ON CONFLICT (tenant_id, service_code) DO NOTHING;
    END IF;

    -- The platform's own record of what it sold follows the entitlement, so the panel shows the
    -- same thing the gate enforces instead of an empty list.
    INSERT INTO tenant_services (tenant_id, service_code, enabled, quota)
    SELECT e.tenant_id, e.service_code, e.state = 'granted', jsonb_build_object()
    FROM entitlements e
    WHERE e.tenant_id = t
    ON CONFLICT (tenant_id, service_code) DO UPDATE
    SET enabled = excluded.enabled, updated_at = now();

    -- The storefront's migration gave every tenant that existed then a profile named after it,
    -- and the shop page's heading is that name. A seeded tenant is created after that migration,
    -- so without this row a fresh stack renders a shop with no name at all.
    --
    -- jsonb_build_object() rather than an empty object literal: this file is run through EF's
    -- ExecuteSqlRaw, which treats the text as a format string, so a literal brace pair in it
    -- throws a FormatException at startup.
    INSERT INTO store_profile (tenant_id, name, colors)
    SELECT x.id, x.name, jsonb_build_object() FROM tenants x WHERE x.id = t
    ON CONFLICT (tenant_id) DO NOTHING;
  END LOOP;
END
$$;

-- The terms a fresh stack starts with: the owner's four numbers and two grace periods, from the
-- current month. A later month is a new row, never an edit.
INSERT INTO billing_versions (effective_month, base_monthly_price, commission_rate_percent,
                              extra_branch_monthly_price, facebook_monthly_price,
                              online_grace_days, offline_grace_days)
VALUES (date_trunc('month', now())::date, 400.00, 2.00, 100.00, 500.00, 10, 20)
ON CONFLICT (effective_month) DO NOTHING;
