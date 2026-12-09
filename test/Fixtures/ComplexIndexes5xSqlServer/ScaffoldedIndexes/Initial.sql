IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
IF SCHEMA_ID(N'fin') IS NULL EXEC(N'CREATE SCHEMA [fin];');

CREATE SEQUENCE [VehicleSequence] START WITH 1 INCREMENT BY 1 NO CYCLE;

CREATE TABLE [accounts] (
    [Id] int NOT NULL IDENTITY,
    [Email] nvarchar(200) NOT NULL,
    [Nick] nvarchar(100) NULL,
    [Kind] nvarchar(50) NOT NULL,
    [Title] nvarchar(200) NOT NULL,
    [GranteeId] int NOT NULL,
    [Rank] int NOT NULL,
    [Score] int NULL,
    [DeletedOn] date NULL,
    [CreatedAt] datetime2 NOT NULL,
    [Contact_City] nvarchar(100) NOT NULL,
    [Contact_Fax] nvarchar(50) NULL,
    [Contact_Phone] nvarchar(50) NOT NULL,
    CONSTRAINT [PK_accounts] PRIMARY KEY ([Id])
);

CREATE TABLE [boats] (
    [Id] int NOT NULL DEFAULT (NEXT VALUE FOR [VehicleSequence]),
    [Plate] nvarchar(20) NOT NULL,
    [Vin] nvarchar(20) NULL,
    [OwnerId] int NOT NULL,
    CONSTRAINT [PK_boats] PRIMARY KEY ([Id])
);

CREATE TABLE [cars] (
    [Id] int NOT NULL DEFAULT (NEXT VALUE FOR [VehicleSequence]),
    [Plate] nvarchar(20) NOT NULL,
    [Vin] nvarchar(20) NULL,
    [OwnerId] int NOT NULL,
    CONSTRAINT [PK_cars] PRIMARY KEY ([Id])
);

CREATE TABLE [fin].[ledgers] (
    [Id] int NOT NULL IDENTITY,
    [BookedAt] datetime2 NOT NULL,
    [Number] int NULL,
    [Memo] nvarchar(100) NOT NULL,
    CONSTRAINT [PK_ledgers] PRIMARY KEY NONCLUSTERED ([Id])
);

CREATE TABLE [members] (
    [Id] int NOT NULL IDENTITY,
    [Handle] nvarchar(100) NOT NULL,
    [Badge] nvarchar(100) NULL,
    [TeamId] int NOT NULL,
    [LeftOn] date NULL,
    CONSTRAINT [PK_members] PRIMARY KEY ([Id])
);

CREATE TABLE [vehicles] (
    [Id] int NOT NULL DEFAULT (NEXT VALUE FOR [VehicleSequence]),
    [Plate] nvarchar(20) NOT NULL,
    [Vin] nvarchar(20) NULL,
    [OwnerId] int NOT NULL,
    CONSTRAINT [PK_vehicles] PRIMARY KEY ([Id])
);

CREATE INDEX [IX_accounts_Contact_City] ON [accounts] ([Contact_City]);

CREATE UNIQUE INDEX [ux_account_fax] ON [accounts] ([Contact_Fax]) INCLUDE ([Rank]) WHERE [Contact_Fax] IS NOT NULL WITH (FILLFACTOR = 80, ONLINE = ON, SORT_IN_TEMPDB = ON, DATA_COMPRESSION = ROW);

CREATE UNIQUE INDEX [ux_account_phone] ON [accounts] ([Contact_Phone]) WHERE [DeletedOn] IS NULL;

CREATE UNIQUE INDEX [ux_account_email_active] ON [accounts] ([Email]) WHERE [DeletedOn] IS NULL;

CREATE INDEX [ix_account_email_all] ON [accounts] ([Email]);

CREATE UNIQUE INDEX [IX_accounts_GranteeId_Kind] ON [accounts] ([GranteeId], [Kind]);

CREATE INDEX [IX_accounts_Kind_Rank] ON [accounts] ([Kind], [Rank] DESC);

CREATE UNIQUE INDEX [ux_account_nick] ON [accounts] ([Nick]) WHERE [Nick] IS NOT NULL;

CREATE UNIQUE INDEX [IX_accounts_Kind_Nick_Score] ON [accounts] ([Kind], [Nick], [Score]) WHERE [Nick] IS NOT NULL AND [Score] IS NOT NULL;

CREATE UNIQUE INDEX [ux_account_score_ranked] ON [accounts] ([Score]) WHERE [Rank] > 0;

CREATE INDEX [IX_accounts_Title_Nick] ON [accounts] ([Title], [Nick]) INCLUDE ([Rank], [Contact_City], [Contact_Phone]) WITH (FILLFACTOR = 70, ONLINE = ON, SORT_IN_TEMPDB = ON, DATA_COMPRESSION = PAGE);

CREATE NONCLUSTERED INDEX [ix_account_rank] ON [accounts] ([Rank]) WITH (DATA_COMPRESSION = NONE);

CREATE INDEX [ix_account_federated] ON [accounts] ([GranteeId], [Rank]) WHERE [DeletedOn] IS NOT NULL AND [Kind] = 'federated';

CREATE INDEX [IX_accounts_CreatedAt] ON [accounts] ([CreatedAt] DESC) WHERE [Score] IS NOT NULL;

CREATE UNIQUE CLUSTERED INDEX [cx_ledger] ON [fin].[ledgers] ([BookedAt], [Number] DESC) WITH (FILLFACTOR = 90, SORT_IN_TEMPDB = ON, DATA_COMPRESSION = PAGE);

CREATE INDEX [IX_ledgers_Memo] ON [fin].[ledgers] ([Memo]);

CREATE UNIQUE INDEX [IX_members_Handle] ON [members] ([Handle]) WHERE [LeftOn] IS NULL;

CREATE UNIQUE INDEX [IX_members_Badge] ON [members] ([Badge]) WHERE [LeftOn] IS NULL;

CREATE UNIQUE INDEX [IX_members_TeamId_Handle] ON [members] ([TeamId], [Handle]) WHERE ([TeamId] > 0) AND ([LeftOn] IS NULL);

CREATE INDEX [IX_members_TeamId] ON [members] ([TeamId]);

CREATE UNIQUE INDEX [ux_vehicle_plate] ON [vehicles] ([Plate]);

CREATE UNIQUE INDEX [ux_vehicle_plate] ON [boats] ([Plate]);

CREATE UNIQUE INDEX [ux_vehicle_plate] ON [cars] ([Plate]);

CREATE UNIQUE INDEX [IX_vehicles_Vin] ON [vehicles] ([Vin]) WHERE [Vin] IS NOT NULL;

CREATE UNIQUE INDEX [IX_boats_Vin] ON [boats] ([Vin]) WHERE [Vin] IS NOT NULL;

CREATE UNIQUE INDEX [IX_cars_Vin] ON [cars] ([Vin]) WHERE [Vin] IS NOT NULL;

CREATE INDEX [IX_vehicles_OwnerId] ON [vehicles] ([OwnerId]);

CREATE INDEX [IX_boats_OwnerId] ON [boats] ([OwnerId]);

CREATE INDEX [IX_cars_OwnerId] ON [cars] ([OwnerId]);

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20260101000000_Initial', N'10.0.15');

COMMIT;
GO

