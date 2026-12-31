-- =============================================
-- Finance Data Conversion Script
-- Version: 1.0.0
-- Description: Converts the stored base amounts of invoices, payments and journal entries from BGN to EUR.
--              An amount in BGN is divided by 1.95583. An amount in EUR stays as it is, with rate 1.
--
-- Before you run it: stop finance and back up finance_invoices, finance_payments and finance_journal.
-- It changes all three databases or none. It is safe to run twice: a second run changes nothing.
-- The last two results must show 0 rows left in BGN and equal debit and credit totals.
--
-- CHG-FEAT-001 – EUR is the base currency of finance
-- SDD-CTRY-001 – Country Strategy Interface (§2.7)
-- SDD-FIN-002 – Journal Entry Lifecycle (§2.8)
-- =============================================
USE [finance_journal];
GO

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @LevPerEuro NUMERIC(6,5) = 1.95583, @EuroPerLev DECIMAL(18,6) = 0.511292;
DECLARE @Invoices INT, @Payments INT, @OpenItems INT, @Allocations INT, @Entries INT, @Lines INT;
DECLARE @EventType NVARCHAR(100) = N'BaseCurrencyConverted';
DECLARE @UserId UNIQUEIDENTIFIER = '00000000-0000-0000-0000-000000000000';
DECLARE @CorrelationId NVARCHAR(100) = CONVERT(NVARCHAR(36), NEWID());
DECLARE @Reason NVARCHAR(1000) = N'CHG-FEAT-001: stored base amounts converted from BGN to EUR at 1.95583';
DECLARE @UnbalancedEntryId UNIQUEIDENTIFIER, @Message NVARCHAR(400);

BEGIN TRY
    BEGIN TRANSACTION;

    -- =============================================
    -- Refuse data that this script cannot convert
    -- =============================================
    IF EXISTS (SELECT 1 FROM [finance_invoices].[finance_invoices].[Invoices]
               WHERE [BaseCurrencyCode] = N'BGN' AND [CurrencyCode] NOT IN (N'BGN', N'EUR'))
        OR EXISTS (SELECT 1 FROM [finance_payments].[payments].[Payments]
                   WHERE [BaseCurrencyCode] = N'BGN' AND [CurrencyCode] NOT IN (N'BGN', N'EUR'))
        OR EXISTS (SELECT 1 FROM [finance_payments].[payments].[InvoiceOpenItems]
                   WHERE [BaseCurrencyCode] = N'BGN' AND [CurrencyCode] NOT IN (N'BGN', N'EUR'))
        OR EXISTS (SELECT 1 FROM [finance_journal].[journal].[JournalEntryLines] AS [line]
                   INNER JOIN [finance_journal].[journal].[JournalEntries] AS [entry] ON [entry].[Id] = [line].[JournalEntryId]
                   WHERE [entry].[BaseCurrencyCode] = N'BGN' AND [line].[CurrencyCode] NOT IN (N'BGN', N'EUR'))
        THROW 51000, N'A record based on BGN has a currency other than BGN and EUR. Nothing was changed.', 1;

    IF EXISTS (SELECT 1 FROM [finance_payments].[payments].[PaymentAllocations] AS [allocation]
               INNER JOIN [finance_payments].[payments].[Payments] AS [payment] ON [payment].[Id] = [allocation].[PaymentId]
               WHERE [payment].[BaseCurrencyCode] = N'BGN' AND [allocation].[RealizedFxDifference] <> 0)
        THROW 51001, N'A match of a payment based on BGN has an exchange difference. Nothing was changed.', 1;

    -- =============================================
    -- Table: Invoices
    -- =============================================
    UPDATE [finance_invoices].[finance_invoices].[Invoices]
    SET [ExchangeRate] = CASE WHEN [CurrencyCode] = N'BGN' THEN @EuroPerLev ELSE 1 END,
        [BaseCurrencyCode] = N'EUR'
    WHERE [BaseCurrencyCode] = N'BGN';
    SET @Invoices = @@ROWCOUNT;

    -- =============================================
    -- Table: PaymentAllocations (before Payments, which hold the base currency)
    -- =============================================
    UPDATE [allocation]
    SET [BaseAllocatedAmount] = CASE WHEN [payment].[CurrencyCode] = N'BGN'
                                     THEN ROUND([allocation].[AllocatedAmount] / @LevPerEuro, 2)
                                     ELSE [allocation].[AllocatedAmount] END
    FROM [finance_payments].[payments].[PaymentAllocations] AS [allocation]
    INNER JOIN [finance_payments].[payments].[Payments] AS [payment] ON [payment].[Id] = [allocation].[PaymentId]
    WHERE [payment].[BaseCurrencyCode] = N'BGN';
    SET @Allocations = @@ROWCOUNT;

    -- =============================================
    -- Table: Payments
    -- =============================================
    UPDATE [finance_payments].[payments].[Payments]
    SET [ExchangeRate] = CASE WHEN [CurrencyCode] = N'BGN' THEN @EuroPerLev ELSE 1 END,
        [BaseAmount] = CASE WHEN [CurrencyCode] = N'BGN' THEN ROUND([Amount] / @LevPerEuro, 2) ELSE [Amount] END,
        [BaseCurrencyCode] = N'EUR'
    WHERE [BaseCurrencyCode] = N'BGN';
    SET @Payments = @@ROWCOUNT;

    -- =============================================
    -- Table: InvoiceOpenItems
    -- =============================================
    UPDATE [finance_payments].[payments].[InvoiceOpenItems]
    SET [BookingExchangeRate] = CASE WHEN [CurrencyCode] = N'BGN' THEN @EuroPerLev ELSE 1 END,
        [BaseCurrencyCode] = N'EUR'
    WHERE [BaseCurrencyCode] = N'BGN';
    SET @OpenItems = @@ROWCOUNT;

    -- =============================================
    -- Table: JournalEntryLines (before JournalEntries, which hold the base currency)
    -- =============================================
    UPDATE [line]
    SET [ExchangeRate] = CASE WHEN [line].[CurrencyCode] = N'BGN' THEN @EuroPerLev ELSE 1 END,
        [BaseDebitAmount] = CASE WHEN [line].[CurrencyCode] = N'BGN'
                                 THEN ROUND([line].[DebitAmount] / @LevPerEuro, 2)
                                 ELSE [line].[DebitAmount] END,
        [BaseCreditAmount] = CASE WHEN [line].[CurrencyCode] = N'BGN'
                                  THEN ROUND([line].[CreditAmount] / @LevPerEuro, 2)
                                  ELSE [line].[CreditAmount] END
    FROM [finance_journal].[journal].[JournalEntryLines] AS [line]
    INNER JOIN [finance_journal].[journal].[JournalEntries] AS [entry] ON [entry].[Id] = [line].[JournalEntryId]
    WHERE [entry].[BaseCurrencyCode] = N'BGN';
    SET @Lines = @@ROWCOUNT;

    -- A cent left by the rounding goes on the largest line of the side with more lines.
    WITH [Leftovers] AS
    (
        SELECT [line].[JournalEntryId],
               SUM([line].[BaseDebitAmount]) - SUM([line].[BaseCreditAmount]) AS [Leftover],
               CASE WHEN SUM(CASE WHEN [line].[DebitAmount] > 0 THEN 1 ELSE 0 END)
                       > SUM(CASE WHEN [line].[CreditAmount] > 0 THEN 1 ELSE 0 END)
                    THEN 1 ELSE 0 END AS [IsDebitSide]
        FROM [finance_journal].[journal].[JournalEntryLines] AS [line]
        INNER JOIN [finance_journal].[journal].[JournalEntries] AS [entry] ON [entry].[Id] = [line].[JournalEntryId]
        WHERE [entry].[BaseCurrencyCode] = N'BGN'
        GROUP BY [line].[JournalEntryId]
        HAVING ABS(SUM([line].[BaseDebitAmount]) - SUM([line].[BaseCreditAmount])) = 0.01
    ),
    [Candidates] AS
    (
        SELECT [line].[Id],
               [leftover].[Leftover],
               [leftover].[IsDebitSide],
               ROW_NUMBER() OVER (PARTITION BY [line].[JournalEntryId]
                                  ORDER BY [line].[DebitAmount] + [line].[CreditAmount] DESC, [line].[LineNumber]) AS [Position]
        FROM [finance_journal].[journal].[JournalEntryLines] AS [line]
        INNER JOIN [Leftovers] AS [leftover] ON [leftover].[JournalEntryId] = [line].[JournalEntryId]
        WHERE ([leftover].[IsDebitSide] = 1 AND [line].[DebitAmount] > 0)
           OR ([leftover].[IsDebitSide] = 0 AND [line].[CreditAmount] > 0)
    )
    UPDATE [line]
    SET [BaseDebitAmount] = [line].[BaseDebitAmount]
                            - CASE WHEN [candidate].[IsDebitSide] = 1 THEN [candidate].[Leftover] ELSE 0 END,
        [BaseCreditAmount] = [line].[BaseCreditAmount]
                             + CASE WHEN [candidate].[IsDebitSide] = 0 THEN [candidate].[Leftover] ELSE 0 END
    FROM [finance_journal].[journal].[JournalEntryLines] AS [line]
    INNER JOIN [Candidates] AS [candidate] ON [candidate].[Id] = [line].[Id]
    WHERE [candidate].[Position] = 1;

    SELECT TOP (1) @UnbalancedEntryId = [line].[JournalEntryId]
    FROM [finance_journal].[journal].[JournalEntryLines] AS [line]
    INNER JOIN [finance_journal].[journal].[JournalEntries] AS [entry] ON [entry].[Id] = [line].[JournalEntryId]
    WHERE [entry].[BaseCurrencyCode] = N'BGN'
    GROUP BY [line].[JournalEntryId]
    HAVING SUM([line].[BaseDebitAmount]) <> SUM([line].[BaseCreditAmount]);

    IF @UnbalancedEntryId IS NOT NULL
    BEGIN
        SET @Message = CONCAT(N'The converted journal entry ', @UnbalancedEntryId, N' is out of balance. Nothing was changed.');
        THROW 51002, @Message, 1;
    END;

    -- =============================================
    -- Table: JournalEntries
    -- =============================================
    UPDATE [finance_journal].[journal].[JournalEntries]
    SET [BaseCurrencyCode] = N'EUR'
    WHERE [BaseCurrencyCode] = N'BGN';
    SET @Entries = @@ROWCOUNT;

    -- =============================================
    -- Table: OperationsEvents (one audit row in each changed database)
    -- =============================================
    IF @Invoices > 0
        INSERT INTO [finance_invoices].[audit].[OperationsEvents]
            ([EventType], [EntityType], [EntityId], [UserId], [Username], [OccurredAt], [CorrelationId],
             [BeforeJson], [AfterJson], [Reason])
        VALUES
            (@EventType, N'Invoice', N'*', @UserId, SUSER_SNAME(), SYSDATETIMEOFFSET(), @CorrelationId,
             CONCAT(N'{"BaseCurrencyCode":"BGN","Invoices":', @Invoices, N'}'),
             CONCAT(N'{"BaseCurrencyCode":"EUR","Invoices":', @Invoices, N'}'),
             @Reason);

    IF @Payments + @OpenItems > 0
        INSERT INTO [finance_payments].[audit].[OperationsEvents]
            ([EventType], [EntityType], [EntityId], [UserId], [Username], [OccurredAt], [CorrelationId],
             [BeforeJson], [AfterJson], [Reason])
        VALUES
            (@EventType, N'Payment', N'*', @UserId, SUSER_SNAME(), SYSDATETIMEOFFSET(), @CorrelationId,
             CONCAT(N'{"BaseCurrencyCode":"BGN","Payments":', @Payments, N',"InvoiceOpenItems":', @OpenItems,
                    N',"PaymentAllocations":', @Allocations, N'}'),
             CONCAT(N'{"BaseCurrencyCode":"EUR","Payments":', @Payments, N',"InvoiceOpenItems":', @OpenItems,
                    N',"PaymentAllocations":', @Allocations, N'}'),
             @Reason);

    IF @Entries > 0
        INSERT INTO [finance_journal].[audit].[OperationsEvents]
            ([EventType], [EntityType], [EntityId], [UserId], [Username], [OccurredAt], [CorrelationId],
             [BeforeJson], [AfterJson], [Reason])
        VALUES
            (@EventType, N'JournalEntry', N'*', @UserId, SUSER_SNAME(), SYSDATETIMEOFFSET(), @CorrelationId,
             CONCAT(N'{"BaseCurrencyCode":"BGN","JournalEntries":', @Entries, N',"JournalEntryLines":', @Lines, N'}'),
             CONCAT(N'{"BaseCurrencyCode":"EUR","JournalEntries":', @Entries, N',"JournalEntryLines":', @Lines, N'}'),
             @Reason);

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0
        ROLLBACK TRANSACTION;

    THROW;
END CATCH;

-- =============================================
-- Check 1: rows left in BGN, expected 0 in every table
-- =============================================
SELECT N'Invoices' AS [TableName], COUNT(*) AS [RowsLeftInBgn]
FROM [finance_invoices].[finance_invoices].[Invoices] WHERE [BaseCurrencyCode] = N'BGN'
UNION ALL
SELECT N'Payments', COUNT(*)
FROM [finance_payments].[payments].[Payments] WHERE [BaseCurrencyCode] = N'BGN'
UNION ALL
SELECT N'InvoiceOpenItems', COUNT(*)
FROM [finance_payments].[payments].[InvoiceOpenItems] WHERE [BaseCurrencyCode] = N'BGN'
UNION ALL
SELECT N'JournalEntries', COUNT(*)
FROM [finance_journal].[journal].[JournalEntries] WHERE [BaseCurrencyCode] = N'BGN';

-- =============================================
-- Check 2: ledger totals in EUR, debit and credit must be equal
-- With the data of 2026-12-30 both are 3805.57
-- =============================================
SELECT SUM([line].[BaseDebitAmount]) AS [TotalDebit], SUM([line].[BaseCreditAmount]) AS [TotalCredit]
FROM [finance_journal].[journal].[JournalEntryLines] AS [line]
INNER JOIN [finance_journal].[journal].[JournalEntries] AS [entry] ON [entry].[Id] = [line].[JournalEntryId]
WHERE [entry].[Status] IN (N'Posted', N'Reversed');
