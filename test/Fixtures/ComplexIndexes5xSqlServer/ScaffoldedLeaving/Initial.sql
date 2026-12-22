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
CREATE TABLE [batch_lines] (
    [Id] int NOT NULL IDENTITY,
    [DepotId] int NOT NULL,
    [Tag] nvarchar(40) NULL,
    CONSTRAINT [PK_batch_lines] PRIMARY KEY ([Id])
);

CREATE TABLE [broken_strings] (
    [Id] int NOT NULL IDENTITY,
    [DepotId] int NOT NULL,
    [Tag] nvarchar(40) NULL,
    CONSTRAINT [PK_broken_strings] PRIMARY KEY ([Id])
);

CREATE TABLE [continued_lines] (
    [Id] int NOT NULL IDENTITY,
    [DepotId] int NOT NULL,
    [Tag] nvarchar(40) NULL,
    CONSTRAINT [PK_continued_lines] PRIMARY KEY ([Id])
);

CREATE TABLE [terminated] (
    [Id] int NOT NULL IDENTITY,
    [DepotId] int NOT NULL,
    [Tag] nvarchar(40) NULL,
    CONSTRAINT [PK_terminated] PRIMARY KEY ([Id])
);

CREATE TABLE [words_of_a_drop] (
    [Id] int NOT NULL IDENTITY,
    [DepotId] int NOT NULL,
    [Tag] nvarchar(40) NULL,
    CONSTRAINT [PK_words_of_a_drop] PRIMARY KEY ([Id])
);

CREATE INDEX [ix_batch_line] ON [batch_lines] ([DepotId]) WHERE [DepotId] > 1 /*
GO
*/ AND [DepotId] < 9;

CREATE INDEX [ix_broken_string] ON [broken_strings] ([DepotId]) WHERE [Tag] <> N'a
b';

CREATE INDEX [ix_continued_line] ON [continued_lines] ([DepotId]) WHERE [DepotId] > 1 /* \
 */ AND [DepotId] < 9;

CREATE INDEX [ix_terminated] ON [terminated] ([DepotId]) WHERE [Tag] IS NULL;;

CREATE INDEX [ix_words_of_a_drop] ON [words_of_a_drop] ([DepotId]) WHERE [DepotId] > 1 /* drop if exists */;

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20260101000000_Initial', N'10.0.15');

COMMIT;
GO

