-- The schema of a LogMyDay v0.7.3 database in SQLite, which v0.7.2 has too, with no data. Such a
-- file was never built by migrations (the oldest were scaffolded for SQL Server): the SQLite export
-- of v0.7.2 created the model's tables and recorded every migration as applied, as below.
--
-- Made at the tag v0.7.3, with Database__Provider=Sqlite:
--   dotnet ef dbcontext script --project src/LogMyDay.Api
-- followed by the migration history of `dotnet ef migrations list`. Never change it to match a
-- later model: the tests of the v0.8.0 split need the old schema.

CREATE TABLE "LogMyDay_ColorSchemes" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_ColorSchemes" PRIMARY KEY AUTOINCREMENT,
    "Name" TEXT NOT NULL,
    "UserId" TEXT NOT NULL,
    "Description" TEXT NULL,
    "DisplayOrder" INTEGER NULL,
    "DateCreated" TEXT NOT NULL
);


CREATE TABLE "LogMyDay_InputTypes" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_InputTypes" PRIMARY KEY,
    "Name" TEXT NOT NULL,
    "IsRangeEditable" INTEGER NOT NULL,
    "IsMinimumEditable" INTEGER NOT NULL,
    "IsMaximumEditable" INTEGER NOT NULL,
    "IsStepEditable" INTEGER NOT NULL,
    "IsRepeatableEditable" INTEGER NOT NULL,
    "Description" TEXT NULL
);


CREATE TABLE "LogMyDay_Patterns" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_Patterns" PRIMARY KEY AUTOINCREMENT,
    "Name" TEXT NOT NULL,
    "PatternValue" TEXT NOT NULL,
    "Description" TEXT NULL
);


CREATE TABLE "LogMyDay_Settings" (
    "Key" TEXT NOT NULL CONSTRAINT "PK_LogMyDay_Settings" PRIMARY KEY,
    "Value" TEXT NOT NULL,
    "Description" TEXT NULL,
    "CreatedUtc" TEXT NOT NULL,
    "UpdatedUtc" TEXT NOT NULL
);


CREATE TABLE "LogMyDay_TagGroups" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_TagGroups" PRIMARY KEY AUTOINCREMENT,
    "Name" TEXT NOT NULL,
    "UserId" TEXT NOT NULL,
    "Description" TEXT NULL,
    "DisplayOrder" INTEGER NULL,
    "DateCreated" TEXT NOT NULL
);


CREATE TABLE "LogMyDay_TagOptionLists" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_TagOptionLists" PRIMARY KEY AUTOINCREMENT,
    "Name" TEXT NOT NULL,
    "UserId" TEXT NULL
);


CREATE TABLE "LogMyDay_Users" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_LogMyDay_Users" PRIMARY KEY,
    "Email" TEXT NOT NULL,
    "DisplayName" TEXT NULL,
    "PasswordHash" TEXT NOT NULL,
    "IsAdmin" INTEGER NOT NULL,
    "Culture" TEXT NOT NULL,
    "TimeZone" TEXT NOT NULL,
    "ActivityDisplayType" TEXT NOT NULL,
    "ActivitySortOrder" TEXT NOT NULL,
    "ActivityPeriodSort" TEXT NOT NULL,
    "CreatedUtc" TEXT NOT NULL,
    "UpdatedUtc" TEXT NOT NULL
);


CREATE TABLE "LogMyDay_ColorSchemeEntries" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_ColorSchemeEntries" PRIMARY KEY AUTOINCREMENT,
    "ColorSchemeId" INTEGER NOT NULL,
    "RangeFrom" REAL NULL,
    "RangeTo" REAL NULL,
    "Color" TEXT NOT NULL,
    "SortOrder" INTEGER NOT NULL,
    "Label" TEXT NULL,
    CONSTRAINT "FK_LogMyDay_ColorSchemeEntries_LogMyDay_ColorSchemes_ColorSchemeId" FOREIGN KEY ("ColorSchemeId") REFERENCES "LogMyDay_ColorSchemes" ("Id") ON DELETE CASCADE
);


CREATE TABLE "LogMyDay_TagOptions" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_TagOptions" PRIMARY KEY AUTOINCREMENT,
    "OptionListId" INTEGER NOT NULL,
    "Value" TEXT NOT NULL,
    "DisplayName" TEXT NULL,
    CONSTRAINT "FK_LogMyDay_TagOptions_LogMyDay_TagOptionLists_OptionListId" FOREIGN KEY ("OptionListId") REFERENCES "LogMyDay_TagOptionLists" ("Id") ON DELETE CASCADE
);


CREATE TABLE "LogMyDay_ApiKeys" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_ApiKeys" PRIMARY KEY AUTOINCREMENT,
    "UserId" TEXT NOT NULL,
    "Name" TEXT NOT NULL,
    "Prefix" TEXT NOT NULL,
    "KeyHash" TEXT NOT NULL,
    "Scope" INTEGER NOT NULL,
    "CreatedUtc" TEXT NOT NULL,
    "ExpiresUtc" TEXT NULL,
    "RevokedUtc" TEXT NULL,
    "LastUsedUtc" TEXT NULL,
    CONSTRAINT "FK_LogMyDay_ApiKeys_LogMyDay_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "LogMyDay_Users" ("Id") ON DELETE CASCADE
);


CREATE TABLE "LogMyDay_EventLogs" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_EventLogs" PRIMARY KEY AUTOINCREMENT,
    "UserId" TEXT NOT NULL,
    "Level" INTEGER NOT NULL,
    "Message" TEXT NOT NULL,
    "CreatedUtc" TEXT NOT NULL,
    CONSTRAINT "FK_LogMyDay_EventLogs_LogMyDay_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "LogMyDay_Users" ("Id") ON DELETE CASCADE
);


CREATE TABLE "LogMyDay_PasswordResets" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_LogMyDay_PasswordResets" PRIMARY KEY,
    "UserId" TEXT NOT NULL,
    "Token" TEXT NOT NULL,
    "ExpiresUtc" TEXT NOT NULL,
    "UsedUtc" TEXT NULL,
    "CreatedUtc" TEXT NOT NULL,
    CONSTRAINT "FK_LogMyDay_PasswordResets_LogMyDay_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "LogMyDay_Users" ("Id") ON DELETE CASCADE
);


CREATE TABLE "LogMyDay_EventLogDetails" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_EventLogDetails" PRIMARY KEY AUTOINCREMENT,
    "EventLogId" INTEGER NOT NULL,
    "Description" TEXT NOT NULL,
    CONSTRAINT "FK_LogMyDay_EventLogDetails_LogMyDay_EventLogs_EventLogId" FOREIGN KEY ("EventLogId") REFERENCES "LogMyDay_EventLogs" ("Id") ON DELETE CASCADE
);


CREATE TABLE "LogMyDay_Activities" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_Activities" PRIMARY KEY AUTOINCREMENT,
    "DateCreated" TEXT NOT NULL,
    "DateStarted" TEXT NOT NULL,
    "DateFinished" TEXT NULL,
    "Description" TEXT NULL,
    "UserId" TEXT NULL,
    "TagId" INTEGER NOT NULL,
    "RuleId" INTEGER NULL,
    "WindowKey" TEXT NULL,
    "RecordId" INTEGER NULL,
    CONSTRAINT "FK_LogMyDay_Activities_LogMyDay_Records_RecordId" FOREIGN KEY ("RecordId") REFERENCES "LogMyDay_Records" ("Id"),
    CONSTRAINT "FK_LogMyDay_Activities_LogMyDay_TagRules_RuleId" FOREIGN KEY ("RuleId") REFERENCES "LogMyDay_TagRules" ("Id"),
    CONSTRAINT "FK_LogMyDay_Activities_LogMyDay_Tags_TagId" FOREIGN KEY ("TagId") REFERENCES "LogMyDay_Tags" ("Id") ON DELETE CASCADE
);


CREATE TABLE "LogMyDay_Quantities" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_Quantities" PRIMARY KEY AUTOINCREMENT,
    "Key" TEXT NOT NULL,
    "BaseUnitId" INTEGER NULL,
    CONSTRAINT "FK_LogMyDay_Quantities_LogMyDay_Units_BaseUnitId" FOREIGN KEY ("BaseUnitId") REFERENCES "LogMyDay_Units" ("Id") ON DELETE RESTRICT
);


CREATE TABLE "LogMyDay_Units" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_Units" PRIMARY KEY AUTOINCREMENT,
    "Key" TEXT NOT NULL,
    "Symbol" TEXT NOT NULL,
    "QuantityId" INTEGER NOT NULL,
    "AToBase" REAL NOT NULL,
    "BToBase" REAL NOT NULL,
    "Decimals" INTEGER NOT NULL,
    CONSTRAINT "FK_LogMyDay_Units_LogMyDay_Quantities_QuantityId" FOREIGN KEY ("QuantityId") REFERENCES "LogMyDay_Quantities" ("Id") ON DELETE CASCADE
);


CREATE TABLE "LogMyDay_Tags" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_Tags" PRIMARY KEY AUTOINCREMENT,
    "TagName" TEXT NOT NULL,
    "Description" TEXT NULL,
    "InputTypeId" INTEGER NULL,
    "IsRequired" INTEGER NOT NULL,
    "TimeGranularity" INTEGER NOT NULL,
    "IsRepeatable" INTEGER NOT NULL,
    "IsRange" INTEGER NOT NULL,
    "PatternId" INTEGER NULL,
    "UserId" TEXT NULL,
    "UnitId" INTEGER NULL,
    "MinValue" REAL NULL,
    "MaxValue" REAL NULL,
    "Step" REAL NULL,
    "DefaultValue" TEXT NULL,
    "OptionListId" INTEGER NULL,
    "GroupId" INTEGER NULL,
    "ColorSchemeId" INTEGER NULL,
    "IsComputed" INTEGER NOT NULL,
    "IsRecordType" INTEGER NOT NULL,
    "RecordTypeId" INTEGER NULL,
    "RecordFieldOrder" INTEGER NULL,
    CONSTRAINT "FK_LogMyDay_Tags_LogMyDay_ColorSchemes_ColorSchemeId" FOREIGN KEY ("ColorSchemeId") REFERENCES "LogMyDay_ColorSchemes" ("Id") ON DELETE SET NULL,
    CONSTRAINT "FK_LogMyDay_Tags_LogMyDay_InputTypes_InputTypeId" FOREIGN KEY ("InputTypeId") REFERENCES "LogMyDay_InputTypes" ("Id"),
    CONSTRAINT "FK_LogMyDay_Tags_LogMyDay_Patterns_PatternId" FOREIGN KEY ("PatternId") REFERENCES "LogMyDay_Patterns" ("Id"),
    CONSTRAINT "FK_LogMyDay_Tags_LogMyDay_TagGroups_GroupId" FOREIGN KEY ("GroupId") REFERENCES "LogMyDay_TagGroups" ("Id") ON DELETE SET NULL,
    CONSTRAINT "FK_LogMyDay_Tags_LogMyDay_TagOptionLists_OptionListId" FOREIGN KEY ("OptionListId") REFERENCES "LogMyDay_TagOptionLists" ("Id") ON DELETE SET NULL,
    CONSTRAINT "FK_LogMyDay_Tags_LogMyDay_Tags_RecordTypeId" FOREIGN KEY ("RecordTypeId") REFERENCES "LogMyDay_Tags" ("Id"),
    CONSTRAINT "FK_LogMyDay_Tags_LogMyDay_Units_UnitId" FOREIGN KEY ("UnitId") REFERENCES "LogMyDay_Units" ("Id") ON DELETE RESTRICT
);


CREATE TABLE "LogMyDay_Records" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_Records" PRIMARY KEY AUTOINCREMENT,
    "UserId" TEXT NOT NULL,
    "RecordTypeId" INTEGER NOT NULL,
    "DateStarted" TEXT NOT NULL,
    "DateCreated" TEXT NOT NULL,
    CONSTRAINT "FK_LogMyDay_Records_LogMyDay_Tags_RecordTypeId" FOREIGN KEY ("RecordTypeId") REFERENCES "LogMyDay_Tags" ("Id") ON DELETE CASCADE
);


CREATE TABLE "LogMyDay_ScanMappings" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_ScanMappings" PRIMARY KEY AUTOINCREMENT,
    "UserId" TEXT NOT NULL,
    "CodeValue" TEXT NOT NULL,
    "CodeType" INTEGER NOT NULL,
    "TagId" INTEGER NOT NULL,
    "DisplayName" TEXT NULL,
    "DefaultDescription" TEXT NULL,
    "IsActive" INTEGER NOT NULL DEFAULT 1,
    "DateCreated" TEXT NOT NULL,
    CONSTRAINT "FK_LogMyDay_ScanMappings_LogMyDay_Tags_TagId" FOREIGN KEY ("TagId") REFERENCES "LogMyDay_Tags" ("Id") ON DELETE CASCADE
);


CREATE TABLE "LogMyDay_TagDayLocks" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_TagDayLocks" PRIMARY KEY AUTOINCREMENT,
    "UserId" TEXT NOT NULL,
    "TagId" INTEGER NOT NULL,
    "Date" TEXT NOT NULL,
    "IsLocked" INTEGER NOT NULL,
    "SetAt" TEXT NOT NULL,
    "SetBy" INTEGER NOT NULL,
    "Reason" TEXT NULL,
    CONSTRAINT "FK_LogMyDay_TagDayLocks_LogMyDay_Tags_TagId" FOREIGN KEY ("TagId") REFERENCES "LogMyDay_Tags" ("Id") ON DELETE CASCADE
);


CREATE TABLE "LogMyDay_TagChecks" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_TagChecks" PRIMARY KEY AUTOINCREMENT,
    "UserId" TEXT NOT NULL,
    "Name" TEXT NOT NULL,
    "Severity" INTEGER NOT NULL,
    "IsEnabled" INTEGER NOT NULL,
    "IfTagId" INTEGER NOT NULL,
    "IfOperator" INTEGER NOT NULL,
    "IfOperand" TEXT NULL,
    "ThenTagId" INTEGER NOT NULL,
    "ThenOperator" INTEGER NOT NULL,
    "ThenOperand" TEXT NULL,
    "DateCreated" TEXT NOT NULL,
    "DateUpdated" TEXT NOT NULL,
    CONSTRAINT "FK_LogMyDay_TagChecks_LogMyDay_Tags_IfTagId" FOREIGN KEY ("IfTagId") REFERENCES "LogMyDay_Tags" ("Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_LogMyDay_TagChecks_LogMyDay_Tags_ThenTagId" FOREIGN KEY ("ThenTagId") REFERENCES "LogMyDay_Tags" ("Id") ON DELETE RESTRICT
);


CREATE TABLE "LogMyDay_TagRules" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_TagRules" PRIMARY KEY AUTOINCREMENT,
    "UserId" TEXT NOT NULL,
    "Name" TEXT NOT NULL,
    "Template" INTEGER NOT NULL,
    "AggregateKind" INTEGER NULL,
    "TargetTagId" INTEGER NOT NULL,
    "IgnoreZero" INTEGER NOT NULL,
    "IsEnabled" INTEGER NOT NULL,
    "EffectiveFrom" TEXT NOT NULL,
    "DateCreated" TEXT NOT NULL,
    "DateUpdated" TEXT NOT NULL,
    CONSTRAINT "FK_LogMyDay_TagRules_LogMyDay_Tags_TargetTagId" FOREIGN KEY ("TargetTagId") REFERENCES "LogMyDay_Tags" ("Id") ON DELETE RESTRICT
);


CREATE TABLE "LogMyDay_TagTriggers" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_TagTriggers" PRIMARY KEY AUTOINCREMENT,
    "UserId" TEXT NOT NULL,
    "Name" TEXT NOT NULL,
    "IsEnabled" INTEGER NOT NULL,
    "IfTagId" INTEGER NOT NULL,
    "IfOperator" INTEGER NOT NULL,
    "IfOperand" TEXT NULL,
    "PromptTagId" INTEGER NOT NULL,
    "Timing" INTEGER NOT NULL,
    "OffsetMinutes" INTEGER NULL,
    "AtTime" TEXT NULL,
    "DateCreated" TEXT NOT NULL,
    "DateUpdated" TEXT NOT NULL,
    CONSTRAINT "FK_LogMyDay_TagTriggers_LogMyDay_Tags_IfTagId" FOREIGN KEY ("IfTagId") REFERENCES "LogMyDay_Tags" ("Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_LogMyDay_TagTriggers_LogMyDay_Tags_PromptTagId" FOREIGN KEY ("PromptTagId") REFERENCES "LogMyDay_Tags" ("Id") ON DELETE RESTRICT
);


CREATE TABLE "LogMyDay_TodoLists" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_TodoLists" PRIMARY KEY AUTOINCREMENT,
    "UserId" TEXT NOT NULL,
    "Name" TEXT NOT NULL,
    "DisplayOrder" INTEGER NOT NULL DEFAULT 0,
    "ShowOnHomepage" INTEGER NOT NULL,
    "DateCreated" TEXT NOT NULL,
    "CompletionTagId" INTEGER NULL,
    "AutoLogMode" INTEGER NOT NULL,
    CONSTRAINT "FK_LogMyDay_TodoLists_LogMyDay_Tags_CompletionTagId" FOREIGN KEY ("CompletionTagId") REFERENCES "LogMyDay_Tags" ("Id") ON DELETE SET NULL
);


CREATE TABLE "LogMyDay_TagRuleCases" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_TagRuleCases" PRIMARY KEY AUTOINCREMENT,
    "RuleId" INTEGER NOT NULL,
    "SortOrder" INTEGER NOT NULL,
    "Operator" INTEGER NOT NULL,
    "Operand" TEXT NULL,
    "ResultValue" TEXT NOT NULL,
    CONSTRAINT "FK_LogMyDay_TagRuleCases_LogMyDay_TagRules_RuleId" FOREIGN KEY ("RuleId") REFERENCES "LogMyDay_TagRules" ("Id") ON DELETE CASCADE
);


CREATE TABLE "LogMyDay_TagRuleSources" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_TagRuleSources" PRIMARY KEY AUTOINCREMENT,
    "RuleId" INTEGER NOT NULL,
    "SourceTagId" INTEGER NOT NULL,
    "Factor" REAL NOT NULL,
    CONSTRAINT "FK_LogMyDay_TagRuleSources_LogMyDay_TagRules_RuleId" FOREIGN KEY ("RuleId") REFERENCES "LogMyDay_TagRules" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_LogMyDay_TagRuleSources_LogMyDay_Tags_SourceTagId" FOREIGN KEY ("SourceTagId") REFERENCES "LogMyDay_Tags" ("Id") ON DELETE RESTRICT
);


CREATE TABLE "LogMyDay_Reminders" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_Reminders" PRIMARY KEY AUTOINCREMENT,
    "UserId" TEXT NOT NULL,
    "Title" TEXT NOT NULL,
    "Notes" TEXT NULL,
    "NotifyAt" TEXT NULL,
    "IsDone" INTEGER NOT NULL DEFAULT 0,
    "DoneAt" TEXT NULL,
    "SkippedAt" TEXT NULL,
    "DisplayOrder" INTEGER NOT NULL DEFAULT 0,
    "DateCreated" TEXT NOT NULL,
    "RecurrenceType" INTEGER NOT NULL,
    "AutoLogMode" INTEGER NOT NULL,
    "CompletionTagId" INTEGER NULL,
    "MonitorFromDate" TEXT NULL,
    "MonitorToDate" TEXT NULL,
    "AllowUnfilled" INTEGER NOT NULL,
    "TriggerId" INTEGER NULL,
    "TriggerDay" TEXT NULL,
    CONSTRAINT "FK_LogMyDay_Reminders_LogMyDay_TagTriggers_TriggerId" FOREIGN KEY ("TriggerId") REFERENCES "LogMyDay_TagTriggers" ("Id"),
    CONSTRAINT "FK_LogMyDay_Reminders_LogMyDay_Tags_CompletionTagId" FOREIGN KEY ("CompletionTagId") REFERENCES "LogMyDay_Tags" ("Id") ON DELETE SET NULL
);


CREATE TABLE "LogMyDay_TodoItems" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_TodoItems" PRIMARY KEY AUTOINCREMENT,
    "ListId" INTEGER NOT NULL,
    "Title" TEXT NOT NULL,
    "Notes" TEXT NULL,
    "StartDate" TEXT NULL,
    "DueDate" TEXT NULL,
    "NotifyAt" TEXT NULL,
    "IsDone" INTEGER NOT NULL DEFAULT 0,
    "DoneAt" TEXT NULL,
    "SkippedAt" TEXT NULL,
    "DisplayOrder" INTEGER NOT NULL DEFAULT 0,
    "DateCreated" TEXT NOT NULL,
    "RecurrenceType" INTEGER NOT NULL,
    "AutoLogMode" INTEGER NOT NULL,
    "CompletionTagId" INTEGER NULL,
    CONSTRAINT "FK_LogMyDay_TodoItems_LogMyDay_Tags_CompletionTagId" FOREIGN KEY ("CompletionTagId") REFERENCES "LogMyDay_Tags" ("Id") ON DELETE SET NULL,
    CONSTRAINT "FK_LogMyDay_TodoItems_LogMyDay_TodoLists_ListId" FOREIGN KEY ("ListId") REFERENCES "LogMyDay_TodoLists" ("Id") ON DELETE CASCADE
);


CREATE TABLE "LogMyDay_ReminderDays" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_LogMyDay_ReminderDays" PRIMARY KEY AUTOINCREMENT,
    "UserId" TEXT NOT NULL,
    "ReminderId" INTEGER NOT NULL,
    "Date" TEXT NOT NULL,
    "IsDone" INTEGER NOT NULL,
    "DoneAt" TEXT NULL,
    "IsSkipped" INTEGER NOT NULL,
    "SkippedAt" TEXT NULL,
    "CompletionValue" TEXT NULL,
    CONSTRAINT "FK_LogMyDay_ReminderDays_LogMyDay_Reminders_ReminderId" FOREIGN KEY ("ReminderId") REFERENCES "LogMyDay_Reminders" ("Id") ON DELETE CASCADE
);


INSERT INTO "LogMyDay_InputTypes" ("Id", "Description", "IsMaximumEditable", "IsMinimumEditable", "IsRangeEditable", "IsRepeatableEditable", "IsStepEditable", "Name")
VALUES (1, 'Whole number input (e.g., 1, 42, -5)', 1, 1, 1, 1, 1, 'Integer');
SELECT changes();

INSERT INTO "LogMyDay_InputTypes" ("Id", "Description", "IsMaximumEditable", "IsMinimumEditable", "IsRangeEditable", "IsRepeatableEditable", "IsStepEditable", "Name")
VALUES (2, 'Free-form text input', 0, 0, 1, 1, 0, 'String');
SELECT changes();

INSERT INTO "LogMyDay_InputTypes" ("Id", "Description", "IsMaximumEditable", "IsMinimumEditable", "IsRangeEditable", "IsRepeatableEditable", "IsStepEditable", "Name")
VALUES (3, 'True/false checkbox input', 0, 0, 1, 0, 0, 'Boolean');
SELECT changes();

INSERT INTO "LogMyDay_InputTypes" ("Id", "Description", "IsMaximumEditable", "IsMinimumEditable", "IsRangeEditable", "IsRepeatableEditable", "IsStepEditable", "Name")
VALUES (4, 'Date selection input', 0, 0, 1, 0, 0, 'Date');
SELECT changes();

INSERT INTO "LogMyDay_InputTypes" ("Id", "Description", "IsMaximumEditable", "IsMinimumEditable", "IsRangeEditable", "IsRepeatableEditable", "IsStepEditable", "Name")
VALUES (5, 'Time selection input', 0, 0, 1, 0, 0, 'Time');
SELECT changes();

INSERT INTO "LogMyDay_InputTypes" ("Id", "Description", "IsMaximumEditable", "IsMinimumEditable", "IsRangeEditable", "IsRepeatableEditable", "IsStepEditable", "Name")
VALUES (6, 'Decimal number with 2 decimal places (e.g., 3.14, 99.99)', 1, 1, 1, 1, 1, 'Decimal, precision 2');
SELECT changes();

INSERT INTO "LogMyDay_InputTypes" ("Id", "Description", "IsMaximumEditable", "IsMinimumEditable", "IsRangeEditable", "IsRepeatableEditable", "IsStepEditable", "Name")
VALUES (7, 'Star rating scale from 0 to 5 (higher is better)', 0, 0, 1, 0, 0, 'Star Rating 0-5');
SELECT changes();

INSERT INTO "LogMyDay_InputTypes" ("Id", "Description", "IsMaximumEditable", "IsMinimumEditable", "IsRangeEditable", "IsRepeatableEditable", "IsStepEditable", "Name")
VALUES (8, 'Star rating scale from 0 to 10 (higher is better)', 0, 0, 1, 0, 0, 'Star Rating 0-10');
SELECT changes();

INSERT INTO "LogMyDay_InputTypes" ("Id", "Description", "IsMaximumEditable", "IsMinimumEditable", "IsRangeEditable", "IsRepeatableEditable", "IsStepEditable", "Name")
VALUES (9, 'Percentage value from 0 to 100', 0, 0, 1, 0, 0, 'Percentage');
SELECT changes();

INSERT INTO "LogMyDay_InputTypes" ("Id", "Description", "IsMaximumEditable", "IsMinimumEditable", "IsRangeEditable", "IsRepeatableEditable", "IsStepEditable", "Name")
VALUES (10, 'Score scale from 0 to 5 (lower is better, e.g. pain, severity)', 0, 0, 1, 0, 0, 'Score 0-5');
SELECT changes();

INSERT INTO "LogMyDay_InputTypes" ("Id", "Description", "IsMaximumEditable", "IsMinimumEditable", "IsRangeEditable", "IsRepeatableEditable", "IsStepEditable", "Name")
VALUES (11, 'Score scale from 0 to 10 (lower is better, e.g. pain, severity)', 0, 0, 1, 0, 0, 'Score 0-10');
SELECT changes();



CREATE INDEX "IX_LogMyDay_Activities_RecordId" ON "LogMyDay_Activities" ("RecordId");


CREATE UNIQUE INDEX "IX_LogMyDay_Activities_RuleId_WindowKey" ON "LogMyDay_Activities" ("RuleId", "WindowKey") WHERE [RuleId] IS NOT NULL;


CREATE INDEX "IX_LogMyDay_Activities_TagId" ON "LogMyDay_Activities" ("TagId");


CREATE INDEX "IX_LogMyDay_Activities_UserId_TagId_DateStarted" ON "LogMyDay_Activities" ("UserId", "TagId", "DateStarted");


CREATE INDEX "IX_LogMyDay_ApiKeys_Prefix" ON "LogMyDay_ApiKeys" ("Prefix");


CREATE INDEX "IX_LogMyDay_ApiKeys_UserId" ON "LogMyDay_ApiKeys" ("UserId");


CREATE INDEX "IX_LogMyDay_ColorSchemeEntries_ColorSchemeId" ON "LogMyDay_ColorSchemeEntries" ("ColorSchemeId");


CREATE INDEX "IX_LogMyDay_ColorSchemes_UserId" ON "LogMyDay_ColorSchemes" ("UserId");


CREATE UNIQUE INDEX "IX_LogMyDay_EventLogDetails_EventLogId" ON "LogMyDay_EventLogDetails" ("EventLogId");


CREATE INDEX "IX_LogMyDay_EventLogs_Level" ON "LogMyDay_EventLogs" ("Level");


CREATE INDEX "IX_LogMyDay_EventLogs_UserId_CreatedUtc" ON "LogMyDay_EventLogs" ("UserId", "CreatedUtc");


CREATE INDEX "IX_LogMyDay_PasswordResets_Token" ON "LogMyDay_PasswordResets" ("Token");


CREATE INDEX "IX_LogMyDay_PasswordResets_UserId" ON "LogMyDay_PasswordResets" ("UserId");


CREATE INDEX "IX_LogMyDay_Quantities_BaseUnitId" ON "LogMyDay_Quantities" ("BaseUnitId");


CREATE INDEX "IX_LogMyDay_Records_RecordTypeId" ON "LogMyDay_Records" ("RecordTypeId");


CREATE INDEX "IX_LogMyDay_Records_UserId_DateStarted" ON "LogMyDay_Records" ("UserId", "DateStarted");


CREATE UNIQUE INDEX "IX_LogMyDay_ReminderDays_ReminderId_Date" ON "LogMyDay_ReminderDays" ("ReminderId", "Date");


CREATE INDEX "IX_LogMyDay_ReminderDays_UserId_Date" ON "LogMyDay_ReminderDays" ("UserId", "Date");


CREATE INDEX "IX_LogMyDay_Reminders_CompletionTagId" ON "LogMyDay_Reminders" ("CompletionTagId");


CREATE UNIQUE INDEX "IX_LogMyDay_Reminders_TriggerId_TriggerDay" ON "LogMyDay_Reminders" ("TriggerId", "TriggerDay") WHERE [TriggerId] IS NOT NULL;


CREATE INDEX "IX_LogMyDay_Reminders_UserId" ON "LogMyDay_Reminders" ("UserId");


CREATE INDEX "IX_LogMyDay_ScanMappings_CodeValue" ON "LogMyDay_ScanMappings" ("CodeValue");


CREATE INDEX "IX_LogMyDay_ScanMappings_TagId" ON "LogMyDay_ScanMappings" ("TagId");


CREATE UNIQUE INDEX "IX_LogMyDay_ScanMappings_UserId_CodeValue" ON "LogMyDay_ScanMappings" ("UserId", "CodeValue");


CREATE UNIQUE INDEX "IX_LogMyDay_Settings_Key" ON "LogMyDay_Settings" ("Key");


CREATE INDEX "IX_LogMyDay_TagDayLocks_TagId" ON "LogMyDay_TagDayLocks" ("TagId");


CREATE UNIQUE INDEX "IX_LogMyDay_TagDayLocks_UserId_TagId_Date" ON "LogMyDay_TagDayLocks" ("UserId", "TagId", "Date");


CREATE INDEX "IX_LogMyDay_TagGroups_UserId" ON "LogMyDay_TagGroups" ("UserId");


CREATE INDEX "IX_LogMyDay_TagChecks_IfTagId" ON "LogMyDay_TagChecks" ("IfTagId");


CREATE INDEX "IX_LogMyDay_TagChecks_ThenTagId" ON "LogMyDay_TagChecks" ("ThenTagId");


CREATE INDEX "IX_LogMyDay_TagChecks_UserId" ON "LogMyDay_TagChecks" ("UserId");


CREATE INDEX "IX_LogMyDay_TagOptions_OptionListId" ON "LogMyDay_TagOptions" ("OptionListId");


CREATE UNIQUE INDEX "IX_LogMyDay_TagRuleCases_RuleId_SortOrder" ON "LogMyDay_TagRuleCases" ("RuleId", "SortOrder");


CREATE UNIQUE INDEX "IX_LogMyDay_TagRules_TargetTagId" ON "LogMyDay_TagRules" ("TargetTagId");


CREATE INDEX "IX_LogMyDay_TagRules_UserId" ON "LogMyDay_TagRules" ("UserId");


CREATE UNIQUE INDEX "IX_LogMyDay_TagRuleSources_RuleId_SourceTagId" ON "LogMyDay_TagRuleSources" ("RuleId", "SourceTagId");


CREATE INDEX "IX_LogMyDay_TagRuleSources_SourceTagId" ON "LogMyDay_TagRuleSources" ("SourceTagId");


CREATE INDEX "IX_LogMyDay_Tags_ColorSchemeId" ON "LogMyDay_Tags" ("ColorSchemeId");


CREATE INDEX "IX_LogMyDay_Tags_GroupId" ON "LogMyDay_Tags" ("GroupId");


CREATE INDEX "IX_LogMyDay_Tags_InputTypeId" ON "LogMyDay_Tags" ("InputTypeId");


CREATE INDEX "IX_LogMyDay_Tags_OptionListId" ON "LogMyDay_Tags" ("OptionListId");


CREATE INDEX "IX_LogMyDay_Tags_PatternId" ON "LogMyDay_Tags" ("PatternId");


CREATE INDEX "IX_LogMyDay_Tags_RecordTypeId" ON "LogMyDay_Tags" ("RecordTypeId");


CREATE INDEX "IX_LogMyDay_Tags_UnitId" ON "LogMyDay_Tags" ("UnitId");


CREATE INDEX "IX_LogMyDay_TagTriggers_IfTagId" ON "LogMyDay_TagTriggers" ("IfTagId");


CREATE INDEX "IX_LogMyDay_TagTriggers_PromptTagId" ON "LogMyDay_TagTriggers" ("PromptTagId");


CREATE INDEX "IX_LogMyDay_TagTriggers_UserId" ON "LogMyDay_TagTriggers" ("UserId");


CREATE INDEX "IX_LogMyDay_TodoItems_CompletionTagId" ON "LogMyDay_TodoItems" ("CompletionTagId");


CREATE INDEX "IX_LogMyDay_TodoItems_ListId" ON "LogMyDay_TodoItems" ("ListId");


CREATE INDEX "IX_LogMyDay_TodoLists_CompletionTagId" ON "LogMyDay_TodoLists" ("CompletionTagId");


CREATE INDEX "IX_LogMyDay_TodoLists_UserId" ON "LogMyDay_TodoLists" ("UserId");


CREATE INDEX "IX_LogMyDay_Units_QuantityId" ON "LogMyDay_Units" ("QuantityId");


CREATE UNIQUE INDEX "IX_LogMyDay_Users_Email" ON "LogMyDay_Users" ("Email");


CREATE TABLE "__EFMigrationsHistory" ("MigrationId" TEXT NOT NULL CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY, "ProductVersion" TEXT NOT NULL);

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20251124154432_InitialCreate', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260106191926_AddInputTypeEditableFlags', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260206164205_AddAppSettings', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260311110454_AddScanMappings', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260313082309_AddTagGroups', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260315101157_AddActivityFilterPreferences', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260322094350_AddTagDescription', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260328105447_AddEventLog', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260329120000_AddScoreTypesAndUnits', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260411165357_FixStringRepeatableEditable', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260430045627_AddTodoLists', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260503075607_TodoItem_RecurrenceAndMonitoring', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260503085754_TodoList_ListType', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260503092837_TodoItem_CompletionTag', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260504052639_TodoItem_FixSqlServerDateTypes', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260504055032_TodoItem_FixSqlServerDateTimeColumns', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260504191604_TodoList_RestoreCompletionTag', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260507053918_TodoItem_Skip', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260509065519_AddTodoDateTimeAndShowOnHomepage', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260515165057_RemoveTagNotifications', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260521194107_AddTodoItemAllowUnfilled', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260524150752_AddTagDayLock', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260524153933_AddReminderTables', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260526054620_MoveRemindersAndDropOldFields', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260529062329_DropReminderListAddUserId', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260606090824_AddReminderDays', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260623064601_AddTodoListCompletionTag', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260626061630_DropReminderMonitorDaysBack', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260709060509_AddColorSchemes', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260918064041_AddApiKeys', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260925182047_AddTagRules', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260928080518_AddTagRuleTemplates', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261015061300_AddRecords', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261116095546_AddTagChecks', '9.0.10');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20261116190252_AddTagTriggers', '9.0.10');
