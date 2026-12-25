-- 116: lets the admin console write what its customer import (#487) and option lists page (#488) change, on live and demo:
-- account profiles, consultancy tasks and account products (import, and its undo), and list values (option lists, and new list
-- values an import adds). 088 only granted list writes on demo, and 107 took back the ones 106 had copied to live.
GRANT INSERT, UPDATE ON samsync.account_profiles, samsync.consultancy_tasks, samsync.lookup_catalog, shared.account_products TO role_admin_api;
