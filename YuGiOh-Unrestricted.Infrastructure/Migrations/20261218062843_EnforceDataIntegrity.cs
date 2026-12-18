using Microsoft.EntityFrameworkCore.Migrations;

namespace YuGiOh_Unrestricted.Infrastructure.Migrations;

public partial class EnforceDataIntegrity : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // The legacy table records no seat. Persisted row order assigns labels without dropping memberships.
        Prepare(migrationBuilder, "CREATE TEMP TABLE T04_MatchPlayers AS SELECT rowid AS LegacyRowId, * FROM MatchPlayers;");
        migrationBuilder.Sql("""
            CREATE TABLE "Cards" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_Cards" PRIMARY KEY,
                "CardId" INTEGER NOT NULL,
                "Name" TEXT NOT NULL,
                "Type" INTEGER NOT NULL,
                "Attack" INTEGER NULL,
                "Defense" INTEGER NULL,
                "Level" INTEGER NULL,
                "Description" TEXT NOT NULL,
                "ImageUrl" TEXT NOT NULL,
                CONSTRAINT "CK_Cards_CardId" CHECK (typeof(CardId) = 'integer' AND CardId BETWEEN 0 AND 2147483647),
                CONSTRAINT "CK_Cards_Type" CHECK (Type IN (0, 1, 2))
            );

            CREATE TABLE "Matches" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_Matches" PRIMARY KEY,
                "Code" TEXT NOT NULL,
                "Turn" INTEGER NOT NULL,
                CONSTRAINT "CK_Matches_Code" CHECK (length(Code) = 6 AND length(CAST(Code AS BLOB)) = 6 AND Code NOT GLOB '*[^0-9A-F]*')
            );

            CREATE TABLE "Users" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_Users" PRIMARY KEY,
                "Nickname" TEXT NOT NULL,
                "PasswordHash" TEXT NOT NULL,
                "RequiresPasswordReset" INTEGER NOT NULL,
                "CredentialVersion" TEXT NOT NULL,
                CONSTRAINT "CK_Users_Credential" CHECK (RequiresPasswordReset IN (0, 1) AND length(CAST(CredentialVersion AS BLOB)) = 36 AND substr(CredentialVersion, 9, 1) = '-' AND substr(CredentialVersion, 14, 1) = '-' AND substr(CredentialVersion, 19, 1) = '-' AND substr(CredentialVersion, 24, 1) = '-' AND length(replace(CredentialVersion, '-', '')) = 32 AND replace(CredentialVersion, '-', '') NOT GLOB '*[^0-9A-F]*' AND (RequiresPasswordReset = 1 OR CredentialVersion <> '00000000-0000-0000-0000-000000000000')),
                CONSTRAINT "CK_Users_Id" CHECK (length(CAST(Id AS BLOB)) = 36 AND substr(Id, 9, 1) = '-' AND substr(Id, 14, 1) = '-' AND substr(Id, 19, 1) = '-' AND substr(Id, 24, 1) = '-' AND length(replace(Id, '-', '')) = 32 AND replace(Id, '-', '') NOT GLOB '*[^0-9A-F]*' AND Id <> '00000000-0000-0000-0000-000000000000'),
                CONSTRAINT "CK_Users_Nickname" CHECK (length(trim(Nickname)) > 0)
            );

            CREATE TABLE "Decks" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_Decks" PRIMARY KEY,
                "UserId" TEXT NOT NULL,
                "Name" TEXT NOT NULL,
                CONSTRAINT "FK_Decks_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
            );

            CREATE TABLE "MatchPlayers" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_MatchPlayers" PRIMARY KEY,
                "MatchId" TEXT NOT NULL,
                "UserId" TEXT NOT NULL,
                "Seat" INTEGER NOT NULL,
                "Nickname" TEXT NOT NULL,
                CONSTRAINT "CK_MatchPlayers_Seat" CHECK (Seat IN (1, 2)),
                CONSTRAINT "FK_MatchPlayers_Matches_MatchId" FOREIGN KEY ("MatchId") REFERENCES "Matches" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_MatchPlayers_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
            );

            CREATE TABLE "UserSessions" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_UserSessions" PRIMARY KEY,
                "UserId" TEXT NOT NULL,
                "CredentialVersion" TEXT NOT NULL,
                "ExpiresAtUtc" TEXT NOT NULL,
                "RevokedAtUtc" TEXT NULL,
                CONSTRAINT "CK_UserSessions_CredentialVersion" CHECK (length(CAST(CredentialVersion AS BLOB)) = 36 AND substr(CredentialVersion, 9, 1) = '-' AND substr(CredentialVersion, 14, 1) = '-' AND substr(CredentialVersion, 19, 1) = '-' AND substr(CredentialVersion, 24, 1) = '-' AND length(replace(CredentialVersion, '-', '')) = 32 AND replace(CredentialVersion, '-', '') NOT GLOB '*[^0-9A-F]*' AND CredentialVersion <> '00000000-0000-0000-0000-000000000000'),
                CONSTRAINT "CK_UserSessions_Dates" CHECK (length(ExpiresAtUtc) = length(CAST(ExpiresAtUtc AS BLOB)) AND strftime('%Y-%m-%d %H:%M:%S', substr(ExpiresAtUtc, 1, 19)) IS substr(ExpiresAtUtc, 1, 19) AND substr(ExpiresAtUtc, 12, 2) < '24' AND (length(ExpiresAtUtc) = 19 OR (length(ExpiresAtUtc) BETWEEN 21 AND 27 AND substr(ExpiresAtUtc, 20, 1) = '.' AND substr(ExpiresAtUtc, 21) NOT GLOB '*[^0-9]*')) AND (RevokedAtUtc IS NULL OR (length(RevokedAtUtc) = length(CAST(RevokedAtUtc AS BLOB)) AND strftime('%Y-%m-%d %H:%M:%S', substr(RevokedAtUtc, 1, 19)) IS substr(RevokedAtUtc, 1, 19) AND substr(RevokedAtUtc, 12, 2) < '24' AND (length(RevokedAtUtc) = 19 OR (length(RevokedAtUtc) BETWEEN 21 AND 27 AND substr(RevokedAtUtc, 20, 1) = '.' AND substr(RevokedAtUtc, 21) NOT GLOB '*[^0-9]*'))))),
                CONSTRAINT "CK_UserSessions_Id" CHECK (length(CAST(Id AS BLOB)) = 36 AND substr(Id, 9, 1) = '-' AND substr(Id, 14, 1) = '-' AND substr(Id, 19, 1) = '-' AND substr(Id, 24, 1) = '-' AND length(replace(Id, '-', '')) = 32 AND replace(Id, '-', '') NOT GLOB '*[^0-9A-F]*' AND Id <> '00000000-0000-0000-0000-000000000000'),
                CONSTRAINT "FK_UserSessions_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
            );

            CREATE TABLE "DeckCards" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_DeckCards" PRIMARY KEY,
                "DeckId" TEXT NOT NULL,
                "CardId" TEXT NOT NULL,
                "Count" INTEGER NOT NULL,
                "Position" INTEGER NOT NULL,
                CONSTRAINT "CK_DeckCards_Count" CHECK (typeof(Count) = 'integer' AND Count BETWEEN 1 AND 2147483647),
                CONSTRAINT "FK_DeckCards_Cards_CardId" FOREIGN KEY ("CardId") REFERENCES "Cards" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_DeckCards_Decks_DeckId" FOREIGN KEY ("DeckId") REFERENCES "Decks" ("Id") ON DELETE CASCADE
            );
            """);
        CopyRows(migrationBuilder, """
            INSERT INTO MatchPlayers (Id, MatchId, UserId, Nickname, Seat)
            SELECT Id, MatchId, UserId, Nickname, ROW_NUMBER() OVER (PARTITION BY MatchId ORDER BY LegacyRowId)
            FROM temp.T04_MatchPlayers;
            """);
        migrationBuilder.Sql("""
            CREATE UNIQUE INDEX "IX_Cards_CardId" ON "Cards" ("CardId") WHERE CardId > 0;
            CREATE INDEX "IX_DeckCards_CardId" ON "DeckCards" ("CardId");
            CREATE UNIQUE INDEX "IX_DeckCards_DeckId_CardId" ON "DeckCards" ("DeckId", "CardId");
            CREATE INDEX "IX_Decks_UserId" ON "Decks" ("UserId");
            CREATE UNIQUE INDEX "IX_Matches_Code" ON "Matches" ("Code");
            CREATE UNIQUE INDEX "IX_MatchPlayers_MatchId_Seat" ON "MatchPlayers" ("MatchId", "Seat");
            CREATE UNIQUE INDEX "IX_MatchPlayers_MatchId_UserId" ON "MatchPlayers" ("MatchId", "UserId");
            CREATE INDEX "IX_MatchPlayers_UserId" ON "MatchPlayers" ("UserId");
            CREATE UNIQUE INDEX "IX_Users_Nickname" ON "Users" ("Nickname");
            CREATE INDEX "IX_UserSessions_ExpiresAtUtc" ON "UserSessions" ("ExpiresAtUtc");
            CREATE INDEX "IX_UserSessions_UserId" ON "UserSessions" ("UserId");
            """);
        VerifyAndRelease(migrationBuilder);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        Prepare(migrationBuilder, "CREATE TEMP TABLE T04_MatchPlayers AS SELECT * FROM MatchPlayers;");
        migrationBuilder.Sql("""
            CREATE TABLE "Cards" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_Cards" PRIMARY KEY,
                "Name" TEXT NOT NULL,
                "Type" INTEGER NOT NULL,
                "Attack" INTEGER NULL,
                "Defense" INTEGER NULL,
                "Level" INTEGER NULL,
                "Description" TEXT NOT NULL,
                "ImageUrl" TEXT NOT NULL,
                "CardId" INTEGER NOT NULL DEFAULT 0);

            CREATE TABLE "Matches" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_Matches" PRIMARY KEY,
                "Code" TEXT NOT NULL,
                "Turn" INTEGER NOT NULL
            );

            CREATE TABLE "Users" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_Users" PRIMARY KEY,
                "Nickname" TEXT NOT NULL,
                "PasswordHash" TEXT NOT NULL,
                "CredentialVersion" TEXT NOT NULL DEFAULT '00000000-0000-0000-0000-000000000000',
                "RequiresPasswordReset" INTEGER NOT NULL DEFAULT 0);

            CREATE TABLE "Decks" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_Decks" PRIMARY KEY,
                "UserId" TEXT NOT NULL,
                "Name" TEXT NOT NULL,
                CONSTRAINT "FK_Decks_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
            );

            CREATE TABLE "MatchPlayers" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_MatchPlayers" PRIMARY KEY,
                "MatchId" TEXT NOT NULL,
                "Nickname" TEXT NOT NULL,
                "UserId" TEXT NOT NULL,
                CONSTRAINT "FK_MatchPlayers_Matches_MatchId" FOREIGN KEY ("MatchId") REFERENCES "Matches" ("Id") ON DELETE CASCADE
            );

            CREATE TABLE "UserSessions" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_UserSessions" PRIMARY KEY,
                "UserId" TEXT NOT NULL,
                "CredentialVersion" TEXT NOT NULL,
                "ExpiresAtUtc" TEXT NOT NULL,
                "RevokedAtUtc" TEXT NULL,
                CONSTRAINT "FK_UserSessions_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
            );

            CREATE TABLE "DeckCards" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_DeckCards" PRIMARY KEY,
                "DeckId" TEXT NOT NULL,
                "CardId" TEXT NOT NULL,
                "Count" INTEGER NOT NULL,
                "Position" INTEGER NOT NULL,
                CONSTRAINT "FK_DeckCards_Cards_CardId" FOREIGN KEY ("CardId") REFERENCES "Cards" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_DeckCards_Decks_DeckId" FOREIGN KEY ("DeckId") REFERENCES "Decks" ("Id") ON DELETE CASCADE
            );
            """);
        CopyRows(migrationBuilder, """
            INSERT INTO MatchPlayers (Id, MatchId, UserId, Nickname)
            SELECT Id, MatchId, UserId, Nickname FROM temp.T04_MatchPlayers ORDER BY MatchId, Seat;
            """);
        migrationBuilder.Sql("""
            CREATE INDEX "IX_DeckCards_CardId" ON "DeckCards" ("CardId");
            CREATE INDEX "IX_DeckCards_DeckId" ON "DeckCards" ("DeckId");
            CREATE INDEX "IX_Decks_UserId" ON "Decks" ("UserId");
            CREATE INDEX "IX_MatchPlayers_MatchId" ON "MatchPlayers" ("MatchId");
            CREATE INDEX "IX_UserSessions_ExpiresAtUtc" ON "UserSessions" ("ExpiresAtUtc");
            CREATE INDEX "IX_UserSessions_UserId" ON "UserSessions" ("UserId");
            CREATE UNIQUE INDEX "IX_Users_Nickname" ON "Users" ("Nickname");
            """);
        VerifyAndRelease(migrationBuilder);
    }

    private static void Prepare(MigrationBuilder migrationBuilder, string captureParticipants)
    {
        // Keep the rebuild transactional and avoid dropping unmanaged objects or cascading into unmanaged tables.
        migrationBuilder.Sql("""
            CREATE TEMP TABLE T04_Verification (
                UnknownSchema INTEGER CONSTRAINT T04_Unexpected_Dependent_Schema CHECK (UnknownSchema = 0),
                ForeignKeyErrors INTEGER CONSTRAINT T04_Invalid_Foreign_Keys CHECK (ForeignKeyErrors = 0)
            );
            INSERT INTO T04_Verification (UnknownSchema, ForeignKeyErrors)
            SELECT
                (SELECT count(*) FROM sqlite_schema
                 WHERE tbl_name IN ('Cards', 'Matches', 'Users', 'Decks', 'MatchPlayers', 'UserSessions', 'DeckCards')
                 AND (type = 'trigger' OR (type = 'index' AND sql IS NOT NULL
                 AND name NOT IN ('IX_DeckCards_CardId', 'IX_DeckCards_DeckId', 'IX_Decks_UserId', 'IX_MatchPlayers_MatchId',
                     'IX_UserSessions_ExpiresAtUtc', 'IX_UserSessions_UserId', 'IX_Users_Nickname', 'IX_Cards_CardId',
                     'IX_DeckCards_DeckId_CardId', 'IX_Matches_Code', 'IX_MatchPlayers_MatchId_Seat', 'IX_MatchPlayers_MatchId_UserId', 'IX_MatchPlayers_UserId'))))
                + (SELECT count(*) FROM sqlite_schema AS s JOIN pragma_foreign_key_list(s.name) AS fk
                   WHERE s.type = 'table' AND s.name NOT IN ('Cards', 'Matches', 'Users', 'Decks', 'MatchPlayers', 'UserSessions', 'DeckCards')
                   AND fk."table" IN ('Cards', 'Matches', 'Users', 'Decks', 'MatchPlayers', 'UserSessions', 'DeckCards')),
                (SELECT count(*) FROM pragma_foreign_key_check);
            """);

        migrationBuilder.Sql(captureParticipants);
        migrationBuilder.Sql("""
            CREATE TEMP TABLE T04_Cards AS SELECT * FROM Cards;
            CREATE TEMP TABLE T04_Matches AS SELECT * FROM Matches;
            CREATE TEMP TABLE T04_Users AS SELECT * FROM Users;
            CREATE TEMP TABLE T04_Decks AS SELECT * FROM Decks;
            CREATE TEMP TABLE T04_UserSessions AS SELECT * FROM UserSessions;
            CREATE TEMP TABLE T04_DeckCards AS SELECT * FROM DeckCards;
            DROP TABLE MatchPlayers;
            DROP TABLE DeckCards;
            DROP TABLE UserSessions;
            DROP TABLE Decks;
            DROP TABLE Cards;
            DROP TABLE Matches;
            DROP TABLE Users;
            """);
    }

    private static void CopyRows(MigrationBuilder migrationBuilder, string copyParticipants)
    {
        migrationBuilder.Sql("""
            INSERT INTO Cards (Id, CardId, Name, Type, Attack, Defense, Level, Description, ImageUrl) SELECT Id, CardId, Name, Type, Attack, Defense, Level, Description, ImageUrl FROM temp.T04_Cards;
            INSERT INTO Matches (Id, Code, Turn) SELECT Id, Code, Turn FROM temp.T04_Matches;
            INSERT INTO Users (Id, Nickname, PasswordHash, CredentialVersion, RequiresPasswordReset) SELECT Id, Nickname, PasswordHash, CredentialVersion, RequiresPasswordReset FROM temp.T04_Users;
            INSERT INTO Decks (Id, UserId, Name) SELECT Id, UserId, Name FROM temp.T04_Decks;
            INSERT INTO UserSessions (Id, UserId, CredentialVersion, ExpiresAtUtc, RevokedAtUtc) SELECT Id, UserId, CredentialVersion, ExpiresAtUtc, RevokedAtUtc FROM temp.T04_UserSessions;
            INSERT INTO DeckCards (Id, DeckId, CardId, "Count", Position) SELECT Id, DeckId, CardId, "Count", Position FROM temp.T04_DeckCards;
            """);
        migrationBuilder.Sql(copyParticipants);
    }

    private static void VerifyAndRelease(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            -- Verify the copied references even when enforcement is disabled on the migration connection.
            INSERT INTO T04_Verification (UnknownSchema, ForeignKeyErrors)
            VALUES (0, (SELECT count(*) FROM pragma_foreign_key_check));
            DROP TABLE temp.T04_Verification;
            DROP TABLE temp.T04_Cards;
            DROP TABLE temp.T04_Matches;
            DROP TABLE temp.T04_Users;
            DROP TABLE temp.T04_Decks;
            DROP TABLE temp.T04_MatchPlayers;
            DROP TABLE temp.T04_UserSessions;
            DROP TABLE temp.T04_DeckCards;
            """);
}
