/* Login support: salted PBKDF2 password hash (never the password) and last successful login for auditing. */
ALTER TABLE security.AppUser ADD
    PasswordHash VARCHAR(200)  NULL,
    LastLoginAt  DATETIME2(0)  NULL;
GO
