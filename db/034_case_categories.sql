-- =============================================================================
-- 034_case_categories.sql
-- Issue #141: a support category on each case, from the fixed list in CaseCategories.cs.
--   - category / subcategory: set by the AI summary, or by a user from the same list.
--   - category_set_by: 'AI' or 'User'. A user's choice is never overwritten by a later AI summary; clearing it
--     hands the case back to the AI. Reports can tell the two apart.
-- Safe to run more than once.
-- =============================================================================

BEGIN;

ALTER TABLE shared.cases ADD COLUMN IF NOT EXISTS category        text;
ALTER TABLE shared.cases ADD COLUMN IF NOT EXISTS subcategory     text;
ALTER TABLE shared.cases ADD COLUMN IF NOT EXISTS category_set_by text;

DO $$ BEGIN
    ALTER TABLE shared.cases ADD CONSTRAINT ck_cases_category_set_by CHECK (category_set_by IN ('AI', 'User'));
EXCEPTION WHEN duplicate_object THEN NULL;
END $$;

CREATE INDEX IF NOT EXISTS ix_cases_category ON shared.cases (category, subcategory);

COMMIT;
