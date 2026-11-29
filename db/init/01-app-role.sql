-- Only runs when the database is created for the first time (empty volume).
-- The role's privileges are granted in the AddAppRole migration.
\getenv app_password POSTGRES_APP_PASSWORD
CREATE ROLE risk_app LOGIN PASSWORD :'app_password';