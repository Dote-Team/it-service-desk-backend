IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [migration_id] nvarchar(150) NOT NULL,
        [product_version] nvarchar(32) NOT NULL,
        CONSTRAINT [pk___ef_migrations_history] PRIMARY KEY ([migration_id])
    );
END;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE SEQUENCE [ticket_number_seq] AS int START WITH 10001 INCREMENT BY 1 NO CYCLE;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [departments] (
        [id] uniqueidentifier NOT NULL,
        [name] nvarchar(150) NOT NULL,
        [parent_id] uniqueidentifier NULL,
        [is_specialist] bit NOT NULL,
        [location] nvarchar(200) NULL,
        [is_active] bit NOT NULL,
        CONSTRAINT [pk_departments] PRIMARY KEY ([id]),
        CONSTRAINT [fk_departments_departments_parent_id] FOREIGN KEY ([parent_id]) REFERENCES [departments] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [escalation_reasons] (
        [id] uniqueidentifier NOT NULL,
        [name] nvarchar(150) NOT NULL,
        [is_active] bit NOT NULL,
        CONSTRAINT [pk_escalation_reasons] PRIMARY KEY ([id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [organizations] (
        [id] uniqueidentifier NOT NULL,
        [name] nvarchar(150) NOT NULL,
        [contact_phone] nvarchar(30) NULL,
        [is_active] bit NOT NULL,
        CONSTRAINT [pk_organizations] PRIMARY KEY ([id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [priorities] (
        [id] uniqueidentifier NOT NULL,
        [code] nvarchar(5) NOT NULL,
        [name] nvarchar(50) NOT NULL,
        [level] tinyint NOT NULL,
        [first_response_minutes] int NOT NULL,
        [resolution_minutes] int NOT NULL,
        [notify_manager] bit NOT NULL,
        CONSTRAINT [pk_priorities] PRIMARY KEY ([id]),
        CONSTRAINT [ck_priorities_first_response] CHECK ([first_response_minutes] > 0),
        CONSTRAINT [ck_priorities_resolution] CHECK ([resolution_minutes] > [first_response_minutes])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [roles] (
        [id] uniqueidentifier NOT NULL,
        [display_name] nvarchar(100) NOT NULL,
        [tier_level] tinyint NULL,
        [name] nvarchar(256) NULL,
        [normalized_name] nvarchar(256) NULL,
        [concurrency_stamp] nvarchar(256) NULL,
        CONSTRAINT [pk_roles] PRIMARY KEY ([id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [shifts] (
        [id] uniqueidentifier NOT NULL,
        [name] nvarchar(50) NOT NULL,
        [start_time] time NOT NULL,
        [end_time] time NOT NULL,
        [sort_order] int NOT NULL,
        CONSTRAINT [pk_shifts] PRIMARY KEY ([id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [templates] (
        [id] uniqueidentifier NOT NULL,
        [type] nvarchar(40) NOT NULL,
        [name] nvarchar(150) NOT NULL,
        [body] nvarchar(4000) NOT NULL,
        [is_active] bit NOT NULL,
        CONSTRAINT [pk_templates] PRIMARY KEY ([id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [ticket_statuses] (
        [id] uniqueidentifier NOT NULL,
        [code] nvarchar(40) NOT NULL,
        [name] nvarchar(100) NOT NULL,
        [requester_label] nvarchar(100) NOT NULL,
        [sort_order] int NOT NULL,
        [pauses_sla] bit NOT NULL,
        [is_closed] bit NOT NULL,
        CONSTRAINT [pk_ticket_statuses] PRIMARY KEY ([id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [users] (
        [id] uniqueidentifier NOT NULL,
        [full_name] nvarchar(150) NOT NULL,
        [user_type] nvarchar(40) NOT NULL,
        [status] nvarchar(40) NOT NULL,
        [department_id] uniqueidentifier NULL,
        [organization_id] uniqueidentifier NULL,
        [location] nvarchar(200) NULL,
        [approved_by_id] uniqueidentifier NULL,
        [approved_at] datetime2 NULL,
        [rejection_reason] nvarchar(500) NULL,
        [last_login_at] datetime2 NULL,
        [created_at] datetime2 NOT NULL,
        [user_name] nvarchar(256) NULL,
        [normalized_user_name] nvarchar(256) NULL,
        [email] nvarchar(256) NULL,
        [normalized_email] nvarchar(256) NULL,
        [email_confirmed] bit NOT NULL,
        [password_hash] nvarchar(500) NULL,
        [security_stamp] nvarchar(256) NULL,
        [concurrency_stamp] nvarchar(256) NULL,
        [phone_number] nvarchar(30) NULL,
        [phone_number_confirmed] bit NOT NULL,
        [two_factor_enabled] bit NOT NULL,
        [lockout_end] datetimeoffset NULL,
        [lockout_enabled] bit NOT NULL,
        [access_failed_count] int NOT NULL,
        CONSTRAINT [pk_users] PRIMARY KEY ([id]),
        CONSTRAINT [fk_users_departments_department_id] FOREIGN KEY ([department_id]) REFERENCES [departments] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_users_organizations_organization_id] FOREIGN KEY ([organization_id]) REFERENCES [organizations] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_users_users_approved_by_id] FOREIGN KEY ([approved_by_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [categories] (
        [id] uniqueidentifier NOT NULL,
        [name] nvarchar(100) NOT NULL,
        [parent_id] uniqueidentifier NULL,
        [default_priority_id] uniqueidentifier NULL,
        [default_department_id] uniqueidentifier NULL,
        [is_active] bit NOT NULL,
        CONSTRAINT [pk_categories] PRIMARY KEY ([id]),
        CONSTRAINT [fk_categories_categories_parent_id] FOREIGN KEY ([parent_id]) REFERENCES [categories] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_categories_departments_default_department_id] FOREIGN KEY ([default_department_id]) REFERENCES [departments] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_categories_priorities_default_priority_id] FOREIGN KEY ([default_priority_id]) REFERENCES [priorities] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [role_claims] (
        [id] int NOT NULL IDENTITY,
        [role_id] uniqueidentifier NOT NULL,
        [claim_type] nvarchar(256) NULL,
        [claim_value] nvarchar(256) NULL,
        CONSTRAINT [pk_role_claims] PRIMARY KEY ([id]),
        CONSTRAINT [fk_role_claims_roles_role_id] FOREIGN KEY ([role_id]) REFERENCES [roles] ([id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [audit_logs] (
        [id] uniqueidentifier NOT NULL,
        [user_id] uniqueidentifier NULL,
        [entity] nvarchar(100) NOT NULL,
        [entity_id] nvarchar(50) NULL,
        [action] nvarchar(50) NOT NULL,
        [details] nvarchar(max) NULL,
        [ip_address] nvarchar(45) NULL,
        [created_at] datetime2 NOT NULL,
        CONSTRAINT [pk_audit_logs] PRIMARY KEY ([id]),
        CONSTRAINT [ck_audit_logs_details_json] CHECK ([details] IS NULL OR ISJSON([details]) = 1),
        CONSTRAINT [fk_audit_logs_users_user_id] FOREIGN KEY ([user_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [refresh_tokens] (
        [id] uniqueidentifier NOT NULL,
        [user_id] uniqueidentifier NOT NULL,
        [token_hash] nvarchar(88) NOT NULL,
        [family_id] uniqueidentifier NOT NULL,
        [created_at] datetime2 NOT NULL,
        [expires_at] datetime2 NOT NULL,
        [created_by_ip] nvarchar(45) NULL,
        [revoked_at] datetime2 NULL,
        [revoked_reason] nvarchar(40) NULL,
        [replaced_by_token_id] uniqueidentifier NULL,
        CONSTRAINT [pk_refresh_tokens] PRIMARY KEY ([id]),
        CONSTRAINT [fk_refresh_tokens_users_user_id] FOREIGN KEY ([user_id]) REFERENCES [users] ([id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [shift_assignments] (
        [id] uniqueidentifier NOT NULL,
        [shift_id] uniqueidentifier NOT NULL,
        [user_id] uniqueidentifier NOT NULL,
        [work_date] date NOT NULL,
        [is_standby] bit NOT NULL,
        CONSTRAINT [pk_shift_assignments] PRIMARY KEY ([id]),
        CONSTRAINT [fk_shift_assignments_shifts_shift_id] FOREIGN KEY ([shift_id]) REFERENCES [shifts] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_shift_assignments_users_user_id] FOREIGN KEY ([user_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [shift_handovers] (
        [id] uniqueidentifier NOT NULL,
        [from_shift_id] uniqueidentifier NOT NULL,
        [to_shift_id] uniqueidentifier NOT NULL,
        [handover_date] date NOT NULL,
        [from_user_id] uniqueidentifier NOT NULL,
        [to_user_id] uniqueidentifier NULL,
        [supervisor_id] uniqueidentifier NULL,
        [status] nvarchar(40) NOT NULL,
        [summary] nvarchar(4000) NULL,
        [report] nvarchar(max) NULL,
        [created_at] datetime2 NOT NULL,
        [submitted_at] datetime2 NULL,
        [received_at] datetime2 NULL,
        [approved_at] datetime2 NULL,
        CONSTRAINT [pk_shift_handovers] PRIMARY KEY ([id]),
        CONSTRAINT [fk_shift_handovers_shifts_from_shift_id] FOREIGN KEY ([from_shift_id]) REFERENCES [shifts] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_shift_handovers_shifts_to_shift_id] FOREIGN KEY ([to_shift_id]) REFERENCES [shifts] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_shift_handovers_users_from_user_id] FOREIGN KEY ([from_user_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_shift_handovers_users_supervisor_id] FOREIGN KEY ([supervisor_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_shift_handovers_users_to_user_id] FOREIGN KEY ([to_user_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [system_settings] (
        [key] nvarchar(100) NOT NULL,
        [value] nvarchar(500) NOT NULL,
        [description] nvarchar(500) NULL,
        [updated_by_id] uniqueidentifier NULL,
        [updated_at] datetime2 NULL,
        CONSTRAINT [pk_system_settings] PRIMARY KEY ([key]),
        CONSTRAINT [fk_system_settings_users_updated_by_id] FOREIGN KEY ([updated_by_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [user_claims] (
        [id] int NOT NULL IDENTITY,
        [user_id] uniqueidentifier NOT NULL,
        [claim_type] nvarchar(256) NULL,
        [claim_value] nvarchar(256) NULL,
        CONSTRAINT [pk_user_claims] PRIMARY KEY ([id]),
        CONSTRAINT [fk_user_claims_users_user_id] FOREIGN KEY ([user_id]) REFERENCES [users] ([id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [user_logins] (
        [login_provider] nvarchar(256) NOT NULL,
        [provider_key] nvarchar(256) NOT NULL,
        [provider_display_name] nvarchar(256) NULL,
        [user_id] uniqueidentifier NOT NULL,
        CONSTRAINT [pk_user_logins] PRIMARY KEY ([login_provider], [provider_key]),
        CONSTRAINT [fk_user_logins_users_user_id] FOREIGN KEY ([user_id]) REFERENCES [users] ([id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [user_roles] (
        [user_id] uniqueidentifier NOT NULL,
        [role_id] uniqueidentifier NOT NULL,
        CONSTRAINT [pk_user_roles] PRIMARY KEY ([user_id], [role_id]),
        CONSTRAINT [fk_user_roles_roles_role_id] FOREIGN KEY ([role_id]) REFERENCES [roles] ([id]) ON DELETE CASCADE,
        CONSTRAINT [fk_user_roles_users_user_id] FOREIGN KEY ([user_id]) REFERENCES [users] ([id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [user_tokens] (
        [user_id] uniqueidentifier NOT NULL,
        [login_provider] nvarchar(256) NOT NULL,
        [name] nvarchar(256) NOT NULL,
        [value] nvarchar(256) NULL,
        CONSTRAINT [pk_user_tokens] PRIMARY KEY ([user_id], [login_provider], [name]),
        CONSTRAINT [fk_user_tokens_users_user_id] FOREIGN KEY ([user_id]) REFERENCES [users] ([id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [tickets] (
        [id] uniqueidentifier NOT NULL,
        [ticket_number] nvarchar(20) NOT NULL,
        [title] nvarchar(200) NOT NULL,
        [description] nvarchar(4000) NOT NULL,
        [requester_id] uniqueidentifier NOT NULL,
        [opened_by_id] uniqueidentifier NULL,
        [contact_phone] nvarchar(30) NULL,
        [channel] nvarchar(40) NOT NULL,
        [location] nvarchar(200) NULL,
        [affected_item] nvarchar(200) NULL,
        [category_id] uniqueidentifier NULL,
        [error_code] nvarchar(100) NULL,
        [first_seen_at] datetime2 NULL,
        [is_recurring] bit NOT NULL,
        [what_changed] nvarchar(1000) NULL,
        [priority_id] uniqueidentifier NOT NULL,
        [status_id] uniqueidentifier NOT NULL,
        [owner_id] uniqueidentifier NULL,
        [assignee_id] uniqueidentifier NULL,
        [assigned_department_id] uniqueidentifier NULL,
        [duplicate_of_id] uniqueidentifier NULL,
        [current_tier] tinyint NOT NULL,
        [tier_started_at] datetime2 NULL,
        [first_response_due_at] datetime2 NOT NULL,
        [resolution_due_at] datetime2 NOT NULL,
        [first_responded_at] datetime2 NULL,
        [sla_paused_at] datetime2 NULL,
        [sla_paused_minutes] int NOT NULL,
        [response_breached] bit NOT NULL,
        [resolution_breached] bit NOT NULL,
        [escalation_count] int NOT NULL,
        [reopen_count] int NOT NULL,
        [resolution_summary] nvarchar(2000) NULL,
        [resolved_at] datetime2 NULL,
        [confirmed_at] datetime2 NULL,
        [closed_at] datetime2 NULL,
        [last_activity_at] datetime2 NOT NULL,
        [created_at] datetime2 NOT NULL,
        [updated_at] datetime2 NULL,
        [row_version] rowversion NOT NULL,
        CONSTRAINT [pk_tickets] PRIMARY KEY ([id]),
        CONSTRAINT [ck_tickets_not_own_duplicate] CHECK ([duplicate_of_id] IS NULL OR [duplicate_of_id] <> [id]),
        CONSTRAINT [ck_tickets_tier] CHECK ([current_tier] BETWEEN 1 AND 3),
        CONSTRAINT [fk_tickets_categories_category_id] FOREIGN KEY ([category_id]) REFERENCES [categories] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_tickets_departments_assigned_department_id] FOREIGN KEY ([assigned_department_id]) REFERENCES [departments] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_tickets_priorities_priority_id] FOREIGN KEY ([priority_id]) REFERENCES [priorities] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_tickets_ticket_statuses_status_id] FOREIGN KEY ([status_id]) REFERENCES [ticket_statuses] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_tickets_tickets_duplicate_of_id] FOREIGN KEY ([duplicate_of_id]) REFERENCES [tickets] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_tickets_users_assignee_id] FOREIGN KEY ([assignee_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_tickets_users_opened_by_id] FOREIGN KEY ([opened_by_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_tickets_users_owner_id] FOREIGN KEY ([owner_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_tickets_users_requester_id] FOREIGN KEY ([requester_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [escalations] (
        [id] uniqueidentifier NOT NULL,
        [ticket_id] uniqueidentifier NOT NULL,
        [from_user_id] uniqueidentifier NOT NULL,
        [to_user_id] uniqueidentifier NULL,
        [to_department_id] uniqueidentifier NULL,
        [from_tier] tinyint NOT NULL,
        [to_tier] tinyint NOT NULL,
        [reason_id] uniqueidentifier NULL,
        [reason_note] nvarchar(1000) NULL,
        [steps_tried] nvarchar(2000) NULL,
        [minutes_spent] int NOT NULL,
        [created_at] datetime2 NOT NULL,
        [accepted_at] datetime2 NULL,
        CONSTRAINT [pk_escalations] PRIMARY KEY ([id]),
        CONSTRAINT [ck_escalations_target] CHECK ([to_user_id] IS NOT NULL OR [to_department_id] IS NOT NULL OR [to_tier] > [from_tier]),
        CONSTRAINT [ck_escalations_tiers] CHECK ([from_tier] BETWEEN 1 AND 3 AND [to_tier] BETWEEN 1 AND 3),
        CONSTRAINT [fk_escalations_departments_to_department_id] FOREIGN KEY ([to_department_id]) REFERENCES [departments] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_escalations_escalation_reasons_reason_id] FOREIGN KEY ([reason_id]) REFERENCES [escalation_reasons] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_escalations_tickets_ticket_id] FOREIGN KEY ([ticket_id]) REFERENCES [tickets] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_escalations_users_from_user_id] FOREIGN KEY ([from_user_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_escalations_users_to_user_id] FOREIGN KEY ([to_user_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [field_visits] (
        [id] uniqueidentifier NOT NULL,
        [ticket_id] uniqueidentifier NOT NULL,
        [technician_id] uniqueidentifier NOT NULL,
        [scheduled_at] datetime2 NOT NULL,
        [status] nvarchar(40) NOT NULL,
        [location] nvarchar(200) NULL,
        [started_at] datetime2 NULL,
        [completed_at] datetime2 NULL,
        [report] nvarchar(4000) NULL,
        [created_at] datetime2 NOT NULL,
        CONSTRAINT [pk_field_visits] PRIMARY KEY ([id]),
        CONSTRAINT [fk_field_visits_tickets_ticket_id] FOREIGN KEY ([ticket_id]) REFERENCES [tickets] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_field_visits_users_technician_id] FOREIGN KEY ([technician_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [handover_items] (
        [id] uniqueidentifier NOT NULL,
        [handover_id] uniqueidentifier NOT NULL,
        [ticket_id] uniqueidentifier NOT NULL,
        [note] nvarchar(1000) NOT NULL,
        CONSTRAINT [pk_handover_items] PRIMARY KEY ([id]),
        CONSTRAINT [fk_handover_items_shift_handovers_handover_id] FOREIGN KEY ([handover_id]) REFERENCES [shift_handovers] ([id]) ON DELETE CASCADE,
        CONSTRAINT [fk_handover_items_tickets_ticket_id] FOREIGN KEY ([ticket_id]) REFERENCES [tickets] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [kb_articles] (
        [id] uniqueidentifier NOT NULL,
        [title] nvarchar(200) NOT NULL,
        [body] nvarchar(max) NOT NULL,
        [category_id] uniqueidentifier NULL,
        [source_ticket_id] uniqueidentifier NULL,
        [author_id] uniqueidentifier NULL,
        [status] nvarchar(40) NOT NULL,
        [approved_by_id] uniqueidentifier NULL,
        [approved_at] datetime2 NULL,
        [is_ai_generated] bit NOT NULL,
        [view_count] int NOT NULL,
        [helpful_count] int NOT NULL,
        [not_helpful_count] int NOT NULL,
        [review_note] nvarchar(1000) NULL,
        [search_text] nvarchar(max) NOT NULL,
        [created_at] datetime2 NOT NULL,
        [updated_at] datetime2 NULL,
        CONSTRAINT [pk_kb_articles] PRIMARY KEY ([id]),
        CONSTRAINT [fk_kb_articles_categories_category_id] FOREIGN KEY ([category_id]) REFERENCES [categories] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_kb_articles_tickets_source_ticket_id] FOREIGN KEY ([source_ticket_id]) REFERENCES [tickets] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_kb_articles_users_approved_by_id] FOREIGN KEY ([approved_by_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_kb_articles_users_author_id] FOREIGN KEY ([author_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [notifications] (
        [id] uniqueidentifier NOT NULL,
        [user_id] uniqueidentifier NOT NULL,
        [ticket_id] uniqueidentifier NULL,
        [type] nvarchar(40) NOT NULL,
        [message] nvarchar(500) NOT NULL,
        [is_read] bit NOT NULL,
        [created_at] datetime2 NOT NULL,
        CONSTRAINT [pk_notifications] PRIMARY KEY ([id]),
        CONSTRAINT [fk_notifications_tickets_ticket_id] FOREIGN KEY ([ticket_id]) REFERENCES [tickets] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_notifications_users_user_id] FOREIGN KEY ([user_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [sla_events] (
        [id] uniqueidentifier NOT NULL,
        [ticket_id] uniqueidentifier NOT NULL,
        [event_type] nvarchar(40) NOT NULL,
        [occurred_at] datetime2 NOT NULL,
        [notified_user_id] uniqueidentifier NULL,
        CONSTRAINT [pk_sla_events] PRIMARY KEY ([id]),
        CONSTRAINT [fk_sla_events_tickets_ticket_id] FOREIGN KEY ([ticket_id]) REFERENCES [tickets] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_sla_events_users_notified_user_id] FOREIGN KEY ([notified_user_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [ticket_ratings] (
        [id] uniqueidentifier NOT NULL,
        [ticket_id] uniqueidentifier NOT NULL,
        [user_id] uniqueidentifier NOT NULL,
        [score] tinyint NOT NULL,
        [comment] nvarchar(1000) NULL,
        [created_at] datetime2 NOT NULL,
        CONSTRAINT [pk_ticket_ratings] PRIMARY KEY ([id]),
        CONSTRAINT [ck_ticket_ratings_score] CHECK ([score] BETWEEN 1 AND 5),
        CONSTRAINT [fk_ticket_ratings_tickets_ticket_id] FOREIGN KEY ([ticket_id]) REFERENCES [tickets] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_ticket_ratings_users_user_id] FOREIGN KEY ([user_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [ticket_updates] (
        [id] uniqueidentifier NOT NULL,
        [ticket_id] uniqueidentifier NOT NULL,
        [author_id] uniqueidentifier NULL,
        [update_type] nvarchar(40) NOT NULL,
        [body] nvarchar(4000) NULL,
        [old_status_id] uniqueidentifier NULL,
        [new_status_id] uniqueidentifier NULL,
        [old_priority_id] uniqueidentifier NULL,
        [new_priority_id] uniqueidentifier NULL,
        [template_id] uniqueidentifier NULL,
        [visible_to_requester] bit NOT NULL,
        [created_at] datetime2 NOT NULL,
        CONSTRAINT [pk_ticket_updates] PRIMARY KEY ([id]),
        CONSTRAINT [fk_ticket_updates_priorities_new_priority_id] FOREIGN KEY ([new_priority_id]) REFERENCES [priorities] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_ticket_updates_priorities_old_priority_id] FOREIGN KEY ([old_priority_id]) REFERENCES [priorities] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_ticket_updates_templates_template_id] FOREIGN KEY ([template_id]) REFERENCES [templates] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_ticket_updates_ticket_statuses_new_status_id] FOREIGN KEY ([new_status_id]) REFERENCES [ticket_statuses] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_ticket_updates_ticket_statuses_old_status_id] FOREIGN KEY ([old_status_id]) REFERENCES [ticket_statuses] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_ticket_updates_tickets_ticket_id] FOREIGN KEY ([ticket_id]) REFERENCES [tickets] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_ticket_updates_users_author_id] FOREIGN KEY ([author_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [ai_suggestions] (
        [id] uniqueidentifier NOT NULL,
        [ticket_id] uniqueidentifier NULL,
        [user_id] uniqueidentifier NULL,
        [query_text] nvarchar(2000) NULL,
        [suggestion_type] nvarchar(40) NOT NULL,
        [suggested_value] nvarchar(4000) NOT NULL,
        [source_ticket_id] uniqueidentifier NULL,
        [source_article_id] uniqueidentifier NULL,
        [confidence] decimal(5,4) NULL,
        [model_name] nvarchar(100) NULL,
        [outcome] nvarchar(40) NOT NULL,
        [decided_by_id] uniqueidentifier NULL,
        [created_at] datetime2 NOT NULL,
        CONSTRAINT [pk_ai_suggestions] PRIMARY KEY ([id]),
        CONSTRAINT [fk_ai_suggestions_kb_articles_source_article_id] FOREIGN KEY ([source_article_id]) REFERENCES [kb_articles] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_ai_suggestions_tickets_source_ticket_id] FOREIGN KEY ([source_ticket_id]) REFERENCES [tickets] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_ai_suggestions_tickets_ticket_id] FOREIGN KEY ([ticket_id]) REFERENCES [tickets] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_ai_suggestions_users_decided_by_id] FOREIGN KEY ([decided_by_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_ai_suggestions_users_user_id] FOREIGN KEY ([user_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [kb_article_votes] (
        [id] uniqueidentifier NOT NULL,
        [article_id] uniqueidentifier NOT NULL,
        [user_id] uniqueidentifier NOT NULL,
        [is_helpful] bit NOT NULL,
        [created_at] datetime2 NOT NULL,
        CONSTRAINT [pk_kb_article_votes] PRIMARY KEY ([id]),
        CONSTRAINT [fk_kb_article_votes_kb_articles_article_id] FOREIGN KEY ([article_id]) REFERENCES [kb_articles] ([id]) ON DELETE CASCADE,
        CONSTRAINT [fk_kb_article_votes_users_user_id] FOREIGN KEY ([user_id]) REFERENCES [users] ([id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE TABLE [ticket_attachments] (
        [id] uniqueidentifier NOT NULL,
        [ticket_id] uniqueidentifier NOT NULL,
        [update_id] uniqueidentifier NULL,
        [uploaded_by_id] uniqueidentifier NOT NULL,
        [file_name] nvarchar(255) NOT NULL,
        [file_path] nvarchar(400) NOT NULL,
        [mime_type] nvarchar(100) NOT NULL,
        [size_bytes] bigint NOT NULL,
        [checksum] nvarchar(64) NOT NULL,
        [created_at] datetime2 NOT NULL,
        CONSTRAINT [pk_ticket_attachments] PRIMARY KEY ([id]),
        CONSTRAINT [fk_ticket_attachments_ticket_updates_update_id] FOREIGN KEY ([update_id]) REFERENCES [ticket_updates] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_ticket_attachments_tickets_ticket_id] FOREIGN KEY ([ticket_id]) REFERENCES [tickets] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_ticket_attachments_users_uploaded_by_id] FOREIGN KEY ([uploaded_by_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_ai_suggestions_decided_by_id] ON [ai_suggestions] ([decided_by_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_ai_suggestions_source_article_id] ON [ai_suggestions] ([source_article_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_ai_suggestions_source_ticket_id] ON [ai_suggestions] ([source_ticket_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_ai_suggestions_suggestion_type_outcome_created_at] ON [ai_suggestions] ([suggestion_type], [outcome], [created_at]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_ai_suggestions_ticket_id] ON [ai_suggestions] ([ticket_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_ai_suggestions_user_id] ON [ai_suggestions] ([user_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_audit_logs_created_at] ON [audit_logs] ([created_at]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_audit_logs_entity_entity_id] ON [audit_logs] ([entity], [entity_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_audit_logs_user_id] ON [audit_logs] ([user_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_categories_default_department_id] ON [categories] ([default_department_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_categories_default_priority_id] ON [categories] ([default_priority_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_categories_parent_id] ON [categories] ([parent_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_departments_parent_id] ON [departments] ([parent_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_escalations_from_user_id] ON [escalations] ([from_user_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_escalations_reason_id] ON [escalations] ([reason_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_escalations_ticket_id] ON [escalations] ([ticket_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_escalations_to_department_id] ON [escalations] ([to_department_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_escalations_to_user_id] ON [escalations] ([to_user_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_field_visits_technician_id_scheduled_at] ON [field_visits] ([technician_id], [scheduled_at]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_field_visits_ticket_id] ON [field_visits] ([ticket_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [ix_handover_items_handover_id_ticket_id] ON [handover_items] ([handover_id], [ticket_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_handover_items_ticket_id] ON [handover_items] ([ticket_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [ix_kb_article_votes_article_id_user_id] ON [kb_article_votes] ([article_id], [user_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_kb_article_votes_user_id] ON [kb_article_votes] ([user_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_kb_articles_approved_by_id] ON [kb_articles] ([approved_by_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_kb_articles_author_id] ON [kb_articles] ([author_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_kb_articles_category_id] ON [kb_articles] ([category_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_kb_articles_source_ticket_id] ON [kb_articles] ([source_ticket_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_kb_articles_status_category_id] ON [kb_articles] ([status], [category_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_kb_articles_status_helpful_count] ON [kb_articles] ([status], [helpful_count]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_notifications_ticket_id] ON [notifications] ([ticket_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_notifications_user_id_is_read_created_at] ON [notifications] ([user_id], [is_read], [created_at]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [ix_organizations_name] ON [organizations] ([name]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [ix_priorities_code] ON [priorities] ([code]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_refresh_tokens_family_id] ON [refresh_tokens] ([family_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [ix_refresh_tokens_token_hash] ON [refresh_tokens] ([token_hash]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_refresh_tokens_user_id_revoked_at] ON [refresh_tokens] ([user_id], [revoked_at]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_role_claims_role_id] ON [role_claims] ([role_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [RoleNameIndex] ON [roles] ([normalized_name]) WHERE [normalized_name] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_shift_assignments_shift_id] ON [shift_assignments] ([shift_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_shift_assignments_user_id] ON [shift_assignments] ([user_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [ix_shift_assignments_work_date_shift_id_user_id] ON [shift_assignments] ([work_date], [shift_id], [user_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_shift_handovers_from_shift_id] ON [shift_handovers] ([from_shift_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_shift_handovers_from_user_id] ON [shift_handovers] ([from_user_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_shift_handovers_handover_date_from_shift_id] ON [shift_handovers] ([handover_date], [from_shift_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_shift_handovers_status_to_user_id] ON [shift_handovers] ([status], [to_user_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_shift_handovers_supervisor_id] ON [shift_handovers] ([supervisor_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_shift_handovers_to_shift_id] ON [shift_handovers] ([to_shift_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_shift_handovers_to_user_id] ON [shift_handovers] ([to_user_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_sla_events_notified_user_id] ON [sla_events] ([notified_user_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [ix_sla_events_ticket_id_event_type] ON [sla_events] ([ticket_id], [event_type]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_system_settings_updated_by_id] ON [system_settings] ([updated_by_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_templates_type_is_active] ON [templates] ([type], [is_active]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_ticket_attachments_ticket_id] ON [ticket_attachments] ([ticket_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_ticket_attachments_update_id] ON [ticket_attachments] ([update_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_ticket_attachments_uploaded_by_id] ON [ticket_attachments] ([uploaded_by_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [ix_ticket_ratings_ticket_id] ON [ticket_ratings] ([ticket_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_ticket_ratings_user_id] ON [ticket_ratings] ([user_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [ix_ticket_statuses_code] ON [ticket_statuses] ([code]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_ticket_updates_author_id] ON [ticket_updates] ([author_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_ticket_updates_new_priority_id] ON [ticket_updates] ([new_priority_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_ticket_updates_new_status_id] ON [ticket_updates] ([new_status_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_ticket_updates_old_priority_id] ON [ticket_updates] ([old_priority_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_ticket_updates_old_status_id] ON [ticket_updates] ([old_status_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_ticket_updates_template_id] ON [ticket_updates] ([template_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_ticket_updates_ticket_id_created_at] ON [ticket_updates] ([ticket_id], [created_at]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_tickets_assigned_department_id] ON [tickets] ([assigned_department_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_tickets_assignee_id] ON [tickets] ([assignee_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_tickets_category_id] ON [tickets] ([category_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_tickets_duplicate_of_id] ON [tickets] ([duplicate_of_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    EXEC(N'CREATE INDEX [ix_tickets_first_response_due_at] ON [tickets] ([first_response_due_at]) WHERE [closed_at] IS NULL AND [first_responded_at] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    EXEC(N'CREATE INDEX [ix_tickets_last_activity_at] ON [tickets] ([last_activity_at]) WHERE [closed_at] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_tickets_opened_by_id] ON [tickets] ([opened_by_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_tickets_owner_id] ON [tickets] ([owner_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_tickets_priority_id] ON [tickets] ([priority_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_tickets_requester_id_created_at] ON [tickets] ([requester_id], [created_at]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    EXEC(N'CREATE INDEX [ix_tickets_resolution_due_at] ON [tickets] ([resolution_due_at]) WHERE [closed_at] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_tickets_status_id_priority_id] ON [tickets] ([status_id], [priority_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [ix_tickets_ticket_number] ON [tickets] ([ticket_number]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_user_claims_user_id] ON [user_claims] ([user_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_user_logins_user_id] ON [user_logins] ([user_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_user_roles_role_id] ON [user_roles] ([role_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [EmailIndex] ON [users] ([normalized_email]) WHERE [normalized_email] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_users_approved_by_id] ON [users] ([approved_by_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_users_department_id] ON [users] ([department_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_users_organization_id] ON [users] ([organization_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    CREATE INDEX [ix_users_user_type_status] ON [users] ([user_type], [status]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UserNameIndex] ON [users] ([normalized_user_name]) WHERE [normalized_user_name] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261009021720_InitialSchema'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([migration_id], [product_version])
    VALUES (N'20261009021720_InitialSchema', N'10.0.13');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261018195642_AiTextEmbeddings'
)
BEGIN
    CREATE TABLE [text_embeddings] (
        [id] uniqueidentifier NOT NULL,
        [source_type] nvarchar(40) NOT NULL,
        [source_id] uniqueidentifier NOT NULL,
        [model] nvarchar(100) NOT NULL,
        [vector] varbinary(4096) NOT NULL,
        [updated_at] datetime2 NOT NULL,
        CONSTRAINT [pk_text_embeddings] PRIMARY KEY ([id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261018195642_AiTextEmbeddings'
)
BEGIN
    CREATE UNIQUE INDEX [ix_text_embeddings_source_type_model_source_id] ON [text_embeddings] ([source_type], [model], [source_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261018195642_AiTextEmbeddings'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([migration_id], [product_version])
    VALUES (N'20261018195642_AiTextEmbeddings', N'10.0.13');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261027120000_MergeTiersIntoSystemsSpecialist'
)
BEGIN
    DECLARE @tier3 uniqueidentifier = (SELECT id FROM roles WHERE normalized_name = N'TIER3');
    IF @tier3 IS NOT NULL
    BEGIN
        INSERT INTO user_roles (user_id, role_id)
        SELECT DISTINCT ur.user_id, @tier3
        FROM user_roles ur
        JOIN roles r ON r.id = ur.role_id
        WHERE r.normalized_name IN (N'TIER1', N'TIER2')
          AND NOT EXISTS (SELECT 1 FROM user_roles x WHERE x.user_id = ur.user_id AND x.role_id = @tier3);
    END;

    DELETE ur FROM user_roles ur JOIN roles r ON r.id = ur.role_id WHERE r.normalized_name IN (N'TIER1', N'TIER2');
    DELETE rc FROM role_claims rc JOIN roles r ON r.id = rc.role_id WHERE r.normalized_name IN (N'TIER1', N'TIER2');
    DELETE FROM roles WHERE normalized_name IN (N'TIER1', N'TIER2');

    UPDATE t SET current_tier = 1
    FROM tickets t JOIN ticket_statuses s ON s.id = t.status_id
    WHERE s.is_closed = 0 AND t.current_tier <> 1;

    UPDATE escalation_reasons SET name = N'يحتاج فريقاً مختصاً'
    WHERE name = N'خارج نطاق المستوى الأول'
      AND NOT EXISTS (SELECT 1 FROM escalation_reasons WHERE name = N'يحتاج فريقاً مختصاً');

    UPDATE system_settings SET description = N'أقصى زمن لمحاولة الحل قبل التصعيد (دقائق)'
    WHERE [key] = N'Sla.Tier1MaxMinutes';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261027120000_MergeTiersIntoSystemsSpecialist'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([migration_id], [product_version])
    VALUES (N'20261027120000_MergeTiersIntoSystemsSpecialist', N'10.0.13');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261027130000_NotificationShownAt'
)
BEGIN
    ALTER TABLE [notifications] ADD [shown_at] datetime2 NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261027130000_NotificationShownAt'
)
BEGIN
    EXEC(N'UPDATE notifications SET shown_at = created_at
    WHERE is_read = 1 OR created_at < DATEADD(day, -3, SYSUTCDATETIME());');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261027130000_NotificationShownAt'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([migration_id], [product_version])
    VALUES (N'20261027130000_NotificationShownAt', N'10.0.13');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261123121251_RbacPermissions'
)
BEGIN
    ALTER TABLE [users] ADD [data_scope_override] nvarchar(40) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261123121251_RbacPermissions'
)
BEGIN
    ALTER TABLE [users] ADD [is_protected] bit NOT NULL DEFAULT CAST(0 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261123121251_RbacPermissions'
)
BEGIN
    ALTER TABLE [roles] ADD [default_data_scope] nvarchar(40) NOT NULL DEFAULT N'Own';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261123121251_RbacPermissions'
)
BEGIN
    ALTER TABLE [roles] ADD [description] nvarchar(300) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261123121251_RbacPermissions'
)
BEGIN
    ALTER TABLE [roles] ADD [is_system] bit NOT NULL DEFAULT CAST(0 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261123121251_RbacPermissions'
)
BEGIN
    ALTER TABLE [roles] ADD [permissions_seeded_at] datetime2 NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261123121251_RbacPermissions'
)
BEGIN
    ALTER TABLE [roles] ADD [rank] int NOT NULL DEFAULT 0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261123121251_RbacPermissions'
)
BEGIN
    CREATE TABLE [permissions] (
        [id] uniqueidentifier NOT NULL,
        [code] nvarchar(100) NOT NULL,
        [module] nvarchar(60) NOT NULL,
        [name] nvarchar(150) NOT NULL,
        [description] nvarchar(500) NULL,
        [is_active] bit NOT NULL,
        [is_sensitive] bit NOT NULL,
        [sort_order] int NOT NULL,
        CONSTRAINT [pk_permissions] PRIMARY KEY ([id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261123121251_RbacPermissions'
)
BEGIN
    CREATE TABLE [shift_supervisors] (
        [id] uniqueidentifier NOT NULL,
        [shift_id] uniqueidentifier NOT NULL,
        [work_date] date NOT NULL,
        [user_id] uniqueidentifier NOT NULL,
        [assigned_by_id] uniqueidentifier NULL,
        [assigned_at] datetime2 NOT NULL,
        [ended_at] datetime2 NULL,
        [ended_by_id] uniqueidentifier NULL,
        CONSTRAINT [pk_shift_supervisors] PRIMARY KEY ([id]),
        CONSTRAINT [fk_shift_supervisors_shifts_shift_id] FOREIGN KEY ([shift_id]) REFERENCES [shifts] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_shift_supervisors_users_assigned_by_id] FOREIGN KEY ([assigned_by_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_shift_supervisors_users_ended_by_id] FOREIGN KEY ([ended_by_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_shift_supervisors_users_user_id] FOREIGN KEY ([user_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261123121251_RbacPermissions'
)
BEGIN
    CREATE TABLE [role_permissions] (
        [role_id] uniqueidentifier NOT NULL,
        [permission_id] uniqueidentifier NOT NULL,
        [granted_by_id] uniqueidentifier NULL,
        [granted_at] datetime2 NOT NULL,
        CONSTRAINT [pk_role_permissions] PRIMARY KEY ([role_id], [permission_id]),
        CONSTRAINT [fk_role_permissions_permissions_permission_id] FOREIGN KEY ([permission_id]) REFERENCES [permissions] ([id]) ON DELETE CASCADE,
        CONSTRAINT [fk_role_permissions_roles_role_id] FOREIGN KEY ([role_id]) REFERENCES [roles] ([id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261123121251_RbacPermissions'
)
BEGIN
    CREATE TABLE [user_permissions] (
        [user_id] uniqueidentifier NOT NULL,
        [permission_id] uniqueidentifier NOT NULL,
        [effect] nvarchar(40) NOT NULL,
        [reason] nvarchar(300) NULL,
        [granted_by_id] uniqueidentifier NULL,
        [granted_at] datetime2 NOT NULL,
        CONSTRAINT [pk_user_permissions] PRIMARY KEY ([user_id], [permission_id]),
        CONSTRAINT [fk_user_permissions_permissions_permission_id] FOREIGN KEY ([permission_id]) REFERENCES [permissions] ([id]) ON DELETE CASCADE,
        CONSTRAINT [fk_user_permissions_users_user_id] FOREIGN KEY ([user_id]) REFERENCES [users] ([id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261123121251_RbacPermissions'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [ux_users_protected] ON [users] ([is_protected]) WHERE [is_protected] = 1');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261123121251_RbacPermissions'
)
BEGIN
    CREATE UNIQUE INDEX [ix_permissions_code] ON [permissions] ([code]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261123121251_RbacPermissions'
)
BEGIN
    CREATE INDEX [ix_role_permissions_permission_id] ON [role_permissions] ([permission_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261123121251_RbacPermissions'
)
BEGIN
    CREATE INDEX [ix_shift_supervisors_assigned_by_id] ON [shift_supervisors] ([assigned_by_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261123121251_RbacPermissions'
)
BEGIN
    CREATE INDEX [ix_shift_supervisors_ended_by_id] ON [shift_supervisors] ([ended_by_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261123121251_RbacPermissions'
)
BEGIN
    CREATE INDEX [ix_shift_supervisors_shift_id] ON [shift_supervisors] ([shift_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261123121251_RbacPermissions'
)
BEGIN
    CREATE INDEX [ix_shift_supervisors_user_id_work_date] ON [shift_supervisors] ([user_id], [work_date]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261123121251_RbacPermissions'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [ux_shift_supervisors_current] ON [shift_supervisors] ([work_date], [shift_id]) WHERE [ended_at] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261123121251_RbacPermissions'
)
BEGIN
    CREATE INDEX [ix_user_permissions_permission_id] ON [user_permissions] ([permission_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261123121251_RbacPermissions'
)
BEGIN
    EXEC(N'SET NOCOUNT ON;
    DECLARE @now datetime2 = SYSUTCDATETIME();

    -- 1. Rename in place: the role ids (and every user_roles row) stay as they are.
    UPDATE roles SET name = N''SuperAdmin'', normalized_name = N''SUPERADMIN''
     WHERE normalized_name = N''ADMIN'' AND NOT EXISTS (SELECT 1 FROM roles WHERE normalized_name = N''SUPERADMIN'');
    UPDATE roles SET name = N''CenterManager'', normalized_name = N''CENTERMANAGER''
     WHERE normalized_name = N''MANAGER'' AND NOT EXISTS (SELECT 1 FROM roles WHERE normalized_name = N''CENTERMANAGER'');
    UPDATE roles SET name = N''NormalUser'', normalized_name = N''NORMALUSER''
     WHERE normalized_name = N''REQUESTER'' AND NOT EXISTS (SELECT 1 FROM roles WHERE normalized_name = N''NORMALUSER'');
    UPDATE roles SET name = N''SystemsSpecialist'', normalized_name = N''SYSTEMSSPECIALIST''
     WHERE normalized_name = N''TIER3'' AND NOT EXISTS (SELECT 1 FROM roles WHERE normalized_name = N''SYSTEMSSPECIALIST'');
    UPDATE roles SET name = N''FieldTechnician'', normalized_name = N''FIELDTECHNICIAN''
     WHERE normalized_name = N''FIELDTECH'' AND NOT EXISTS (SELECT 1 FROM roles WHERE normalized_name = N''FIELDTECHNICIAN'');

    -- 2. The structure''s roles (created here if missing; the seeder completes labels and permissions).
    DECLARE @defs TABLE (name nvarchar(256), display nvarchar(100), rnk int, sys bit, scope nvarchar(40));
    INSERT @defs VALUES
        (N''SuperAdmin'', N''مدير النظام'', 100, 1, N''All''),
        (N''CenterManager'', N''مدير المركز'', 50, 1, N''Center''),
        (N''DepartmentManager'', N''مسؤول القسم'', 20, 1, N''Department''),
        (N''NormalUser'', N''مستخدم'', 0, 1, N''Own''),
        (N''SystemsSpecialist'', N''أخصائي الأنظمة'', 10, 0, N''Center''),
        (N''FieldTechnician'', N''فني ميداني'', 10, 0, N''Center'');
    INSERT INTO roles (id, name, normalized_name, concurrency_stamp, display_name, rank, is_system, default_data_scope)
    SELECT NEWID(), d.name, UPPER(d.name), CONVERT(nvarchar(36), NEWID()), d.display, d.rnk, d.sys, d.scope
      FROM @defs d WHERE NOT EXISTS (SELECT 1 FROM roles r WHERE r.normalized_name = UPPER(d.name));
    UPDATE r SET rank = d.rnk, is_system = d.sys, default_data_scope = d.scope
      FROM roles r JOIN @defs d ON r.normalized_name = UPPER(d.name);

    DECLARE @superAdmin uniqueidentifier = (SELECT id FROM roles WHERE normalized_name = N''SUPERADMIN'');
    DECLARE @center uniqueidentifier = (SELECT id FROM roles WHERE normalized_name = N''CENTERMANAGER'');
    DECLARE @normal uniqueidentifier = (SELECT id FROM roles WHERE normalized_name = N''NORMALUSER'');
    DECLARE @specialist uniqueidentifier = (SELECT id FROM roles WHERE normalized_name = N''SYSTEMSSPECIALIST'');

    -- 3. Catalog rows the grants below need (placeholders: the seeder fills names and modules on start-up).
    INSERT INTO permissions (id, code, module, name, is_active, is_sensitive, sort_order)
    SELECT NEWID(), v.code, N''-'', v.code, 1, 0, 0
      FROM (VALUES (N''Tickets.View''), (N''Tickets.Oversee''), (N''Tickets.Cancel''), (N''Tickets.ChangePriority''),
                   (N''Shifts.ManageSchedule''), (N''Shifts.CallStandby''), (N''Handovers.Approve''),
                   (N''Reports.Dashboard''), (N''Reports.View''), (N''Reports.Export''), (N''Ratings.View''),
                   (N''Alerts.SlaEscalation''), (N''Alerts.LowRatings'')) v(code)
     WHERE NOT EXISTS (SELECT 1 FROM permissions p WHERE p.code = v.code);

    CREATE TABLE #review (user_id uniqueidentifier, old_role nvarchar(256) NULL, new_role nvarchar(256) NULL, note nvarchar(400));

    -- 4. Shift supervisors: supervising is now an assignment on a shift; they keep what they could do as grants.
    INSERT #review SELECT DISTINCT ur.user_id, N''Supervisor'', N''SystemsSpecialist'',
           N''Supervisor role removed: kept its abilities as user-level grants; assign them as shift supervisor where needed''
      FROM user_roles ur JOIN roles r ON r.id = ur.role_id WHERE r.normalized_name = N''SUPERVISOR'';
    INSERT INTO user_permissions (user_id, permission_id, effect, reason, granted_at)
    SELECT DISTINCT ur.user_id, p.id, N''Grant'', N''ترحيل الأدوار: كان مشرف وردية'', @now
      FROM user_roles ur JOIN roles r ON r.id = ur.role_id CROSS JOIN permissions p
     WHERE r.normalized_name = N''SUPERVISOR'' AND p.code IN (N''Tickets.Oversee'', N''Tickets.Cancel'', N''Tickets.ChangePriority'', N''Shifts.ManageSchedule'', N''Shifts.CallStandby'', N''Handovers.Approve'', N''Reports.Dashboard'', N''Reports.View'', N''Reports.Export'', N''Ratings.View'', N''Alerts.SlaEscalation'', N''Alerts.LowRatings'')
       AND NOT EXISTS (SELECT 1 FROM user_permissions x WHERE x.user_id = ur.user_id AND x.permission_id = p.id);
    INSERT INTO user_roles (user_id, role_id)
    SELECT DISTINCT ur.user_id, @specialist FROM user_roles ur JOIN roles r ON r.id = ur.role_id
     WHERE r.normalized_name = N''SUPERVISOR''
       AND NOT EXISTS (SELECT 1 FROM user_roles x WHERE x.user_id = ur.user_id AND x.role_id = @specialist);

    -- 5. Quality coordinators: normal users who keep reading reports, ratings and the board (center-wide).
    INSERT #review SELECT DISTINCT ur.user_id, N''QualityCoordinator'', N''NormalUser'',
           N''QualityCoordinator role removed: kept reports, ratings and ticket board read access as grants (scope Center)''
      FROM user_roles ur JOIN roles r ON r.id = ur.role_id WHERE r.normalized_name = N''QUALITYCOORDINATOR'';
    INSERT INTO user_permissions (user_id, permission_id, effect, reason, granted_at)
    SELECT DISTINCT ur.user_id, p.id, N''Grant'', N''ترحيل الأدوار: كان منسق الجودة والتقارير'', @now
      FROM user_roles ur JOIN roles r ON r.id = ur.role_id CROSS JOIN permissions p
     WHERE r.normalized_name = N''QUALITYCOORDINATOR'' AND p.code IN (N''Tickets.View'', N''Reports.Dashboard'', N''Reports.View'', N''Reports.Export'', N''Ratings.View'', N''Alerts.LowRatings'')
       AND NOT EXISTS (SELECT 1 FROM user_permissions x WHERE x.user_id = ur.user_id AND x.permission_id = p.id);
    UPDATE u SET data_scope_override = N''Center'' FROM users u
     WHERE EXISTS (SELECT 1 FROM user_roles ur JOIN roles r ON r.id = ur.role_id
                   WHERE ur.user_id = u.id AND r.normalized_name = N''QUALITYCOORDINATOR'');
    INSERT INTO user_roles (user_id, role_id)
    SELECT DISTINCT ur.user_id, @normal FROM user_roles ur JOIN roles r ON r.id = ur.role_id
     WHERE r.normalized_name = N''QUALITYCOORDINATOR''
       AND NOT EXISTS (SELECT 1 FROM user_roles x WHERE x.user_id = ur.user_id AND x.role_id = @normal);

    -- 6. External requesters are normal users; user_type keeps them External.
    INSERT INTO user_roles (user_id, role_id)
    SELECT DISTINCT ur.user_id, @normal FROM user_roles ur JOIN roles r ON r.id = ur.role_id
     WHERE r.normalized_name = N''EXTERNALREQUESTER''
       AND NOT EXISTS (SELECT 1 FROM user_roles x WHERE x.user_id = ur.user_id AND x.role_id = @normal);

    -- 7. The removed roles go (their users were moved above).
    DELETE ur FROM user_roles ur JOIN roles r ON r.id = ur.role_id
     WHERE r.normalized_name IN (N''SUPERVISOR'', N''QUALITYCOORDINATOR'', N''EXTERNALREQUESTER'');
    DELETE rc FROM role_claims rc JOIN roles r ON r.id = rc.role_id
     WHERE r.normalized_name IN (N''SUPERVISOR'', N''QUALITYCOORDINATOR'', N''EXTERNALREQUESTER'');
    DELETE FROM roles WHERE normalized_name IN (N''SUPERVISOR'', N''QUALITYCOORDINATOR'', N''EXTERNALREQUESTER'');

    -- 8. One protected super admin: the "admin" account if it holds the role, else the oldest. Others → center manager.
    DECLARE @primary uniqueidentifier = (
        SELECT TOP 1 u.id FROM users u JOIN user_roles ur ON ur.user_id = u.id
         WHERE ur.role_id = @superAdmin
         ORDER BY CASE WHEN u.normalized_user_name = N''ADMIN'' THEN 0 ELSE 1 END, u.created_at);
    IF @primary IS NOT NULL
    BEGIN
        UPDATE users SET is_protected = 1 WHERE id = @primary;
        INSERT #review SELECT ur.user_id, N''Admin'', N''CenterManager'',
               N''Only one super admin is kept: moved to CenterManager (grant extra permissions if needed)''
          FROM user_roles ur WHERE ur.role_id = @superAdmin AND ur.user_id <> @primary;
        INSERT INTO user_roles (user_id, role_id)
        SELECT ur.user_id, @center FROM user_roles ur
         WHERE ur.role_id = @superAdmin AND ur.user_id <> @primary
           AND NOT EXISTS (SELECT 1 FROM user_roles x WHERE x.user_id = ur.user_id AND x.role_id = @center);
        DELETE FROM user_roles WHERE role_id = @superAdmin AND user_id <> @primary;
    END;

    -- 9. One role per user: keep the highest rank.
    INSERT #review SELECT ur.user_id, r.name, NULL, N''Had several roles: kept the highest-ranked one''
      FROM user_roles ur JOIN roles r ON r.id = ur.role_id
     WHERE EXISTS (SELECT 1 FROM user_roles ur2 JOIN roles r2 ON r2.id = ur2.role_id
                   WHERE ur2.user_id = ur.user_id AND (r2.rank > r.rank OR (r2.rank = r.rank AND r2.id < r.id)));
    DELETE ur FROM user_roles ur JOIN roles r ON r.id = ur.role_id
     WHERE EXISTS (SELECT 1 FROM user_roles ur2 JOIN roles r2 ON r2.id = ur2.role_id
                   WHERE ur2.user_id = ur.user_id AND (r2.rank > r.rank OR (r2.rank = r.rank AND r2.id < r.id)));

    -- 10. External accounts are normal users only.
    INSERT #review SELECT ur.user_id, r.name, N''NormalUser'', N''External account held a staff role: moved to NormalUser''
      FROM user_roles ur JOIN roles r ON r.id = ur.role_id JOIN users u ON u.id = ur.user_id
     WHERE u.user_type = N''External'' AND ur.role_id <> @normal;
    DELETE ur FROM user_roles ur JOIN users u ON u.id = ur.user_id
     WHERE u.user_type = N''External'' AND ur.role_id <> @normal;
    INSERT INTO user_roles (user_id, role_id)
    SELECT u.id, @normal FROM users u
     WHERE u.user_type = N''External'' AND NOT EXISTS (SELECT 1 FROM user_roles ur WHERE ur.user_id = u.id);

    -- 11. Anyone left without a role becomes a normal user (least privilege).
    INSERT #review SELECT u.id, NULL, N''NormalUser'', N''Had no role: given NormalUser''
      FROM users u WHERE NOT EXISTS (SELECT 1 FROM user_roles ur WHERE ur.user_id = u.id);
    INSERT INTO user_roles (user_id, role_id)
    SELECT u.id, @normal FROM users u WHERE NOT EXISTS (SELECT 1 FROM user_roles ur WHERE ur.user_id = u.id);

    -- 12. The decisions to review, in the audit log.
    INSERT INTO audit_logs (id, user_id, entity, entity_id, action, details, ip_address, created_at)
    SELECT NEWID(), NULL, N''RoleMigration'', CONVERT(nvarchar(50), rv.user_id), N''NeedsReview'',
           (SELECT rv.old_role AS [from], rv.new_role AS [to], rv.note AS note FOR JSON PATH, WITHOUT_ARRAY_WRAPPER),
           NULL, @now
      FROM #review rv;
    DROP TABLE #review;

    -- 13. Tokens issued under the old roles stop at once (clients refresh and get the new access).
    UPDATE users SET security_stamp = CONVERT(nvarchar(36), NEWID());');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261123121251_RbacPermissions'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([migration_id], [product_version])
    VALUES (N'20261123121251_RbacPermissions', N'10.0.13');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    ALTER TABLE [categories] DROP CONSTRAINT [fk_categories_departments_default_department_id];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    ALTER TABLE [escalations] DROP CONSTRAINT [fk_escalations_departments_to_department_id];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    ALTER TABLE [tickets] DROP CONSTRAINT [fk_tickets_departments_assigned_department_id];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    ALTER TABLE [users] DROP CONSTRAINT [fk_users_departments_department_id];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    EXEC sp_rename N'[departments]', N'units', 'OBJECT';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    EXEC sp_rename N'pk_departments', N'pk_units', N'OBJECT';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    EXEC sp_rename N'fk_departments_departments_parent_id', N'fk_units_units_parent_id', N'OBJECT';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    EXEC sp_rename N'[units].[ix_departments_parent_id]', N'ix_units_parent_id', 'INDEX';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    DROP INDEX [ix_users_user_type_status] ON [users];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    ALTER TABLE [escalations] DROP CONSTRAINT [ck_escalations_target];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    DECLARE @var nvarchar(max);
    SELECT @var = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[users]') AND [c].[name] = N'user_type');
    IF @var IS NOT NULL EXEC(N'ALTER TABLE [users] DROP CONSTRAINT ' + @var + ';');
    ALTER TABLE [users] DROP COLUMN [user_type];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    EXEC sp_rename N'[users].[department_id]', N'unit_id', 'COLUMN';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    EXEC sp_rename N'[users].[ix_users_department_id]', N'ix_users_unit_id', 'INDEX';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    EXEC sp_rename N'[tickets].[assigned_department_id]', N'assigned_unit_id', 'COLUMN';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    EXEC sp_rename N'[tickets].[ix_tickets_assigned_department_id]', N'ix_tickets_assigned_unit_id', 'INDEX';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    EXEC sp_rename N'[escalations].[to_department_id]', N'to_unit_id', 'COLUMN';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    EXEC sp_rename N'[escalations].[ix_escalations_to_department_id]', N'ix_escalations_to_unit_id', 'INDEX';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    EXEC sp_rename N'[categories].[default_department_id]', N'default_unit_id', 'COLUMN';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    EXEC sp_rename N'[categories].[ix_categories_default_department_id]', N'ix_categories_default_unit_id', 'INDEX';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    CREATE INDEX [ix_users_status] ON [users] ([status]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    EXEC(N'ALTER TABLE [escalations] ADD CONSTRAINT [ck_escalations_target] CHECK ([to_user_id] IS NOT NULL OR [to_unit_id] IS NOT NULL OR [to_tier] > [from_tier])');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    ALTER TABLE [categories] ADD CONSTRAINT [fk_categories_units_default_unit_id] FOREIGN KEY ([default_unit_id]) REFERENCES [units] ([id]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    ALTER TABLE [escalations] ADD CONSTRAINT [fk_escalations_units_to_unit_id] FOREIGN KEY ([to_unit_id]) REFERENCES [units] ([id]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    ALTER TABLE [tickets] ADD CONSTRAINT [fk_tickets_units_assigned_unit_id] FOREIGN KEY ([assigned_unit_id]) REFERENCES [units] ([id]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    ALTER TABLE [users] ADD CONSTRAINT [fk_users_units_unit_id] FOREIGN KEY ([unit_id]) REFERENCES [units] ([id]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    EXEC(N'SET NOCOUNT ON;
    DECLARE @now datetime2 = SYSUTCDATETIME();

    -- 1. Codes and enum names that carried "Department".
    UPDATE permissions SET code = N''Units.Manage'', name = N''إدارة الوحدات'', description = N''إضافة الوحدات وتعديلها وتفعيلها.''
     WHERE code = N''Departments.Manage'';
    UPDATE roles SET default_data_scope = N''Unit'' WHERE default_data_scope = N''Department'';
    UPDATE users SET data_scope_override = N''Unit'' WHERE data_scope_override = N''Department'';

    -- 2. مسؤول القسم becomes مسؤول الوحدة (same role, same permissions).
    UPDATE roles SET name = N''UnitManager'', normalized_name = N''UNITMANAGER'', display_name = N''مسؤول الوحدة'',
           description = N''يتابع بلاغات وحدته وموظفيها؛ صلاحياته يحددها مدير النظام.''
     WHERE normalized_name = N''DEPARTMENTMANAGER'';

    -- 3. المستخدم التقني (its default permissions are added by the seeder, once).
    IF NOT EXISTS (SELECT 1 FROM roles WHERE normalized_name = N''TECHNICALUSER'')
        INSERT INTO roles (id, name, normalized_name, concurrency_stamp, display_name, description, tier_level, rank,
                           is_system, default_data_scope, permissions_seeded_at)
        VALUES (NEWID(), N''TechnicalUser'', N''TECHNICALUSER'', CONVERT(nvarchar(36), NEWID()), N''المستخدم التقني'',
                N''يستلم البلاغات ويعالجها ضمن وحدته؛ صلاحياته يحددها مدير النظام.'', NULL, 10, 1, N''Unit'', NULL);
    DECLARE @unitUser uniqueidentifier = (SELECT id FROM roles WHERE normalized_name = N''TECHNICALUSER'');

    -- 4. The former support-team starter roles become المستخدم التقني; field technicians keep field work as a
    --    personal grant, so nobody loses what they did before.
    DECLARE @perform uniqueidentifier = (SELECT id FROM permissions WHERE code = N''FieldVisits.Perform'');
    IF @perform IS NOT NULL
        INSERT INTO user_permissions (user_id, permission_id, effect, reason, granted_by_id, granted_at)
        SELECT ur.user_id, @perform, N''Grant'', N''كان فنياً ميدانياً قبل إعادة هيكلة الأدوار'', NULL, @now
          FROM user_roles ur JOIN roles r ON r.id = ur.role_id
         WHERE r.normalized_name = N''FIELDTECHNICIAN''
           AND NOT EXISTS (SELECT 1 FROM user_permissions up WHERE up.user_id = ur.user_id AND up.permission_id = @perform);

    INSERT INTO audit_logs (id, user_id, entity, entity_id, action, details, ip_address, created_at)
    SELECT NEWID(), NULL, N''RoleMigration'', CONVERT(nvarchar(50), ur.user_id), N''MovedToTechnicalUser'',
           (SELECT r.name AS [from], N''TechnicalUser'' AS [to] FOR JSON PATH, WITHOUT_ARRAY_WRAPPER), NULL, @now
      FROM user_roles ur JOIN roles r ON r.id = ur.role_id
     WHERE r.normalized_name IN (N''SYSTEMSSPECIALIST'', N''FIELDTECHNICIAN'');

    INSERT INTO user_roles (user_id, role_id)
    SELECT DISTINCT ur.user_id, @unitUser
      FROM user_roles ur JOIN roles r ON r.id = ur.role_id
     WHERE r.normalized_name IN (N''SYSTEMSSPECIALIST'', N''FIELDTECHNICIAN'')
       AND NOT EXISTS (SELECT 1 FROM user_roles x WHERE x.user_id = ur.user_id AND x.role_id = @unitUser);
    DELETE ur FROM user_roles ur JOIN roles r ON r.id = ur.role_id
     WHERE r.normalized_name IN (N''SYSTEMSSPECIALIST'', N''FIELDTECHNICIAN'');
    DELETE rp FROM role_permissions rp JOIN roles r ON r.id = rp.role_id
     WHERE r.normalized_name IN (N''SYSTEMSSPECIALIST'', N''FIELDTECHNICIAN'');
    DELETE FROM roles WHERE normalized_name IN (N''SYSTEMSSPECIALIST'', N''FIELDTECHNICIAN'');

    -- 5. The three units of the center; any other unit stays for history but is switched off.
    INSERT INTO units (id, name, parent_id, is_specialist, location, is_active)
    SELECT NEWID(), v.name, NULL, 1, NULL, 1
      FROM (VALUES (N''الكور''), (N''الفني''), (N''التقني'')) v(name)
     WHERE NOT EXISTS (SELECT 1 FROM units u WHERE u.name = v.name);
    UPDATE units SET is_active = 0, parent_id = NULL WHERE name NOT IN (N''الكور'', N''الفني'', N''التقني'');

    -- 6. Tokens issued under the old roles stop at once (clients refresh and get the new access).
    UPDATE users SET security_stamp = CONVERT(nvarchar(36), NEWID());');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125082403_UnitsAndFixedRoles'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([migration_id], [product_version])
    VALUES (N'20261125082403_UnitsAndFixedRoles', N'10.0.13');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125094251_CommonIssues'
)
BEGIN
    ALTER TABLE [tickets] ADD [common_issue_id] uniqueidentifier NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125094251_CommonIssues'
)
BEGIN
    CREATE TABLE [common_issues] (
        [id] uniqueidentifier NOT NULL,
        [title] nvarchar(200) NOT NULL,
        [solution] nvarchar(2000) NOT NULL,
        [verification] nvarchar(1000) NULL,
        [group] nvarchar(100) NULL,
        [category_id] uniqueidentifier NULL,
        [sort_order] int NOT NULL,
        [is_active] bit NOT NULL,
        [search_text] nvarchar(4000) NOT NULL,
        [created_at] datetime2 NOT NULL,
        [updated_at] datetime2 NULL,
        CONSTRAINT [pk_common_issues] PRIMARY KEY ([id]),
        CONSTRAINT [fk_common_issues_categories_category_id] FOREIGN KEY ([category_id]) REFERENCES [categories] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125094251_CommonIssues'
)
BEGIN
    CREATE INDEX [ix_tickets_common_issue_id] ON [tickets] ([common_issue_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125094251_CommonIssues'
)
BEGIN
    CREATE INDEX [ix_common_issues_category_id] ON [common_issues] ([category_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125094251_CommonIssues'
)
BEGIN
    CREATE INDEX [ix_common_issues_is_active_group_sort_order] ON [common_issues] ([is_active], [group], [sort_order]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125094251_CommonIssues'
)
BEGIN
    ALTER TABLE [tickets] ADD CONSTRAINT [fk_tickets_common_issues_common_issue_id] FOREIGN KEY ([common_issue_id]) REFERENCES [common_issues] ([id]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125094251_CommonIssues'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([migration_id], [product_version])
    VALUES (N'20261125094251_CommonIssues', N'10.0.13');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125105058_RemoveTicketFormFields'
)
BEGIN
    DECLARE @var1 nvarchar(max);
    SELECT @var1 = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[tickets]') AND [c].[name] = N'affected_item');
    IF @var1 IS NOT NULL EXEC(N'ALTER TABLE [tickets] DROP CONSTRAINT ' + @var1 + ';');
    ALTER TABLE [tickets] DROP COLUMN [affected_item];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125105058_RemoveTicketFormFields'
)
BEGIN
    DECLARE @var2 nvarchar(max);
    SELECT @var2 = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[tickets]') AND [c].[name] = N'error_code');
    IF @var2 IS NOT NULL EXEC(N'ALTER TABLE [tickets] DROP CONSTRAINT ' + @var2 + ';');
    ALTER TABLE [tickets] DROP COLUMN [error_code];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125105058_RemoveTicketFormFields'
)
BEGIN
    DECLARE @var3 nvarchar(max);
    SELECT @var3 = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[tickets]') AND [c].[name] = N'is_recurring');
    IF @var3 IS NOT NULL EXEC(N'ALTER TABLE [tickets] DROP CONSTRAINT ' + @var3 + ';');
    ALTER TABLE [tickets] DROP COLUMN [is_recurring];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125105058_RemoveTicketFormFields'
)
BEGIN
    DECLARE @var4 nvarchar(max);
    SELECT @var4 = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[tickets]') AND [c].[name] = N'what_changed');
    IF @var4 IS NOT NULL EXEC(N'ALTER TABLE [tickets] DROP CONSTRAINT ' + @var4 + ';');
    ALTER TABLE [tickets] DROP COLUMN [what_changed];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125105058_RemoveTicketFormFields'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([migration_id], [product_version])
    VALUES (N'20261125105058_RemoveTicketFormFields', N'10.0.13');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125112322_PickupViolations'
)
BEGIN
    CREATE TABLE [pickup_violations] (
        [id] uniqueidentifier NOT NULL,
        [ticket_id] uniqueidentifier NOT NULL,
        [user_id] uniqueidentifier NOT NULL,
        [unit_id] uniqueidentifier NULL,
        [ticket_created_at] datetime2 NOT NULL,
        [due_at] datetime2 NOT NULL,
        [status] nvarchar(40) NOT NULL,
        [raised_at] datetime2 NULL,
        [cleared_at] datetime2 NULL,
        [on_duty_count] int NOT NULL,
        CONSTRAINT [pk_pickup_violations] PRIMARY KEY ([id]),
        CONSTRAINT [fk_pickup_violations_tickets_ticket_id] FOREIGN KEY ([ticket_id]) REFERENCES [tickets] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_pickup_violations_units_unit_id] FOREIGN KEY ([unit_id]) REFERENCES [units] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_pickup_violations_users_user_id] FOREIGN KEY ([user_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125112322_PickupViolations'
)
BEGIN
    CREATE INDEX [ix_pickup_violations_status_due_at] ON [pickup_violations] ([status], [due_at]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125112322_PickupViolations'
)
BEGIN
    CREATE UNIQUE INDEX [ix_pickup_violations_ticket_id_user_id] ON [pickup_violations] ([ticket_id], [user_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125112322_PickupViolations'
)
BEGIN
    CREATE INDEX [ix_pickup_violations_unit_id] ON [pickup_violations] ([unit_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125112322_PickupViolations'
)
BEGIN
    CREATE INDEX [ix_pickup_violations_user_id_status] ON [pickup_violations] ([user_id], [status]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125112322_PickupViolations'
)
BEGIN
    EXEC(N'IF NOT EXISTS (SELECT 1 FROM permissions WHERE code = N''Violations.View'')
        INSERT INTO permissions (id, code, module, name, description, is_active, is_sensitive, sort_order)
        VALUES (NEWID(), N''Violations.View'', N''المخالفات'', N''عرض مخالفات الاستلام'',
                N''من كان متاحاً في الوردية ولم يستلم تذكرة جديدة خلال المهلة (ضمن نطاق وحدته).'', 1, 0, 0);
    INSERT INTO role_permissions (role_id, permission_id, granted_by_id, granted_at)
    SELECT r.id, p.id, NULL, SYSUTCDATETIME()
      FROM roles r CROSS JOIN permissions p
     WHERE r.normalized_name = N''UNITMANAGER'' AND p.code IN (N''Tickets.ChangePriority'', N''Violations.View'')
       AND NOT EXISTS (SELECT 1 FROM role_permissions x WHERE x.role_id = r.id AND x.permission_id = p.id);');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125112322_PickupViolations'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([migration_id], [product_version])
    VALUES (N'20261125112322_PickupViolations', N'10.0.13');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125190000_UnitManagerDefaults'
)
BEGIN
    EXEC(N'INSERT INTO role_permissions (role_id, permission_id, granted_by_id, granted_at)
    SELECT r.id, p.id, NULL, SYSUTCDATETIME()
      FROM roles r CROSS JOIN permissions p
     WHERE r.normalized_name = N''UNITMANAGER''
       AND p.code IN (N''Handovers.Approve'', N''Handovers.Submit'', N''Handovers.Receive'', N''FieldVisits.Manage'')
       AND NOT EXISTS (SELECT 1 FROM role_permissions x WHERE x.role_id = r.id AND x.permission_id = p.id);');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125190000_UnitManagerDefaults'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([migration_id], [product_version])
    VALUES (N'20261125190000_UnitManagerDefaults', N'10.0.13');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125190739_PerformanceIndexes'
)
BEGIN
    EXEC(N'UPDATE t SET closed_at = COALESCE(t.updated_at, t.last_activity_at, SYSUTCDATETIME())
      FROM tickets t JOIN ticket_statuses s ON s.id = t.status_id
     WHERE s.is_closed = 1 AND t.closed_at IS NULL;');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125190739_PerformanceIndexes'
)
BEGIN
    DROP INDEX [ix_ticket_updates_author_id] ON [ticket_updates];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125190739_PerformanceIndexes'
)
BEGIN
    EXEC(N'CREATE INDEX [ix_tickets_assigned_unit_id1] ON [tickets] ([assigned_unit_id]) INCLUDE ([priority_id], [resolution_due_at], [sla_paused_at], [owner_id], [assignee_id], [requester_id]) WHERE [closed_at] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125190739_PerformanceIndexes'
)
BEGIN
    EXEC(N'CREATE INDEX [ix_tickets_closed_at] ON [tickets] ([closed_at]) WHERE [closed_at] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125190739_PerformanceIndexes'
)
BEGIN
    CREATE INDEX [ix_tickets_created_at] ON [tickets] ([created_at]) INCLUDE ([channel], [priority_id], [category_id], [duplicate_of_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125190739_PerformanceIndexes'
)
BEGIN
    EXEC(N'CREATE INDEX [ix_tickets_resolved_at] ON [tickets] ([resolved_at]) INCLUDE ([priority_id], [owner_id], [created_at], [response_breached], [resolution_breached], [escalation_count], [reopen_count]) WHERE [resolved_at] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125190739_PerformanceIndexes'
)
BEGIN
    CREATE INDEX [ix_ticket_updates_author_id_update_type_created_at] ON [ticket_updates] ([author_id], [update_type], [created_at]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125190739_PerformanceIndexes'
)
BEGIN
    CREATE INDEX [ix_notifications_user_id_created_at] ON [notifications] ([user_id], [created_at] DESC) INCLUDE ([is_read], [type], [ticket_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261125190739_PerformanceIndexes'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([migration_id], [product_version])
    VALUES (N'20261125190739_PerformanceIndexes', N'10.0.13');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261126090000_DisableAccountLockout'
)
BEGIN
    UPDATE users SET lockout_enabled = 0, lockout_end = NULL, access_failed_count = 0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261126090000_DisableAccountLockout'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([migration_id], [product_version])
    VALUES (N'20261126090000_DisableAccountLockout', N'10.0.13');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261126110000_FixedFifteenMinuteSla'
)
BEGIN
    ALTER TABLE [priorities] DROP CONSTRAINT [ck_priorities_resolution];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261126110000_FixedFifteenMinuteSla'
)
BEGIN
    EXEC(N'ALTER TABLE [priorities] ADD CONSTRAINT [ck_priorities_resolution] CHECK ([resolution_minutes] >= [first_response_minutes])');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261126110000_FixedFifteenMinuteSla'
)
BEGIN
    UPDATE priorities
       SET resolution_minutes = 15,
           first_response_minutes = CASE WHEN first_response_minutes > 15 THEN 15 ELSE first_response_minutes END;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261126110000_FixedFifteenMinuteSla'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([migration_id], [product_version])
    VALUES (N'20261126110000_FixedFifteenMinuteSla', N'10.0.13');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261126120000_SlaExtensions'
)
BEGIN
    ALTER TABLE [tickets] ADD [sla_extended_minutes] int NOT NULL DEFAULT 0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261126120000_SlaExtensions'
)
BEGIN
    ALTER TABLE [tickets] ADD [sla_extension_late] bit NOT NULL DEFAULT CAST(0 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261126120000_SlaExtensions'
)
BEGIN
    CREATE TABLE [sla_extensions] (
        [id] uniqueidentifier NOT NULL,
        [ticket_id] uniqueidentifier NOT NULL,
        [user_id] uniqueidentifier NOT NULL,
        [unit_id] uniqueidentifier NULL,
        [shift_name] nvarchar(100) NULL,
        [minutes] int NOT NULL,
        [reason] nvarchar(1000) NOT NULL,
        [elapsed_minutes] int NOT NULL,
        [minutes_since_taken] int NULL,
        [previous_due_at] datetime2 NOT NULL,
        [new_due_at] datetime2 NOT NULL,
        [was_late] bit NOT NULL,
        [created_at] datetime2 NOT NULL,
        CONSTRAINT [pk_sla_extensions] PRIMARY KEY ([id]),
        CONSTRAINT [ck_sla_extensions_minutes] CHECK ([minutes] BETWEEN 1 AND 240),
        CONSTRAINT [fk_sla_extensions_tickets_ticket_id] FOREIGN KEY ([ticket_id]) REFERENCES [tickets] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_sla_extensions_units_unit_id] FOREIGN KEY ([unit_id]) REFERENCES [units] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_sla_extensions_users_user_id] FOREIGN KEY ([user_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261126120000_SlaExtensions'
)
BEGIN
    CREATE INDEX [ix_sla_extensions_created_at] ON [sla_extensions] ([created_at]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261126120000_SlaExtensions'
)
BEGIN
    CREATE UNIQUE INDEX [ix_sla_extensions_ticket_id] ON [sla_extensions] ([ticket_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261126120000_SlaExtensions'
)
BEGIN
    CREATE INDEX [ix_sla_extensions_unit_id] ON [sla_extensions] ([unit_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261126120000_SlaExtensions'
)
BEGIN
    CREATE INDEX [ix_sla_extensions_user_id_created_at] ON [sla_extensions] ([user_id], [created_at]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261126120000_SlaExtensions'
)
BEGIN
    EXEC(N'IF NOT EXISTS (SELECT 1 FROM permissions WHERE code = N''SlaExtensions.View'')
        INSERT INTO permissions (id, code, module, name, description, is_active, is_sensitive, sort_order)
        VALUES (NEWID(), N''SlaExtensions.View'', N''المخالفات'', N''عرض تمديدات وقت الحل'',
                N''من مدّد وقت حل تذكرة، وكم، ولماذا (ضمن نطاق وحدته).'', 1, 0, 0);
    INSERT INTO role_permissions (role_id, permission_id, granted_by_id, granted_at)
    SELECT r.id, p.id, NULL, SYSUTCDATETIME()
      FROM roles r CROSS JOIN permissions p
     WHERE r.normalized_name = N''UNITMANAGER'' AND p.code = N''SlaExtensions.View''
       AND NOT EXISTS (SELECT 1 FROM role_permissions x WHERE x.role_id = r.id AND x.permission_id = p.id);');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261126120000_SlaExtensions'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([migration_id], [product_version])
    VALUES (N'20261126120000_SlaExtensions', N'10.0.13');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261126130000_ActivityLogs'
)
BEGIN
    CREATE TABLE [activity_logs] (
        [id] bigint NOT NULL IDENTITY,
        [occurred_at] datetime2 NOT NULL,
        [user_id] uniqueidentifier NULL,
        [user_name] nvarchar(256) NULL,
        [full_name] nvarchar(200) NULL,
        [role] nvarchar(100) NULL,
        [ip_address] nvarchar(64) NULL,
        [user_agent] nvarchar(300) NULL,
        [method] nvarchar(10) NOT NULL,
        [path] nvarchar(400) NOT NULL,
        [query] nvarchar(1000) NULL,
        [action] nvarchar(100) NOT NULL,
        [category] nvarchar(50) NOT NULL,
        [description] nvarchar(300) NOT NULL,
        [is_write] bit NOT NULL,
        [entity_type] nvarchar(50) NULL,
        [entity_id] nvarchar(64) NULL,
        [status_code] int NOT NULL,
        [succeeded] bit NOT NULL,
        [error_code] nvarchar(100) NULL,
        [error_message] nvarchar(500) NULL,
        [duration_ms] int NOT NULL,
        [request_body] nvarchar(4000) NULL,
        [trace_id] nvarchar(64) NULL,
        CONSTRAINT [pk_activity_logs] PRIMARY KEY ([id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261126130000_ActivityLogs'
)
BEGIN
    CREATE INDEX [ix_activity_logs_category_occurred_at] ON [activity_logs] ([category], [occurred_at]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261126130000_ActivityLogs'
)
BEGIN
    CREATE INDEX [ix_activity_logs_entity_type_entity_id] ON [activity_logs] ([entity_type], [entity_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261126130000_ActivityLogs'
)
BEGIN
    CREATE INDEX [ix_activity_logs_occurred_at] ON [activity_logs] ([occurred_at]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261126130000_ActivityLogs'
)
BEGIN
    CREATE INDEX [ix_activity_logs_user_id_occurred_at] ON [activity_logs] ([user_id], [occurred_at]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261126130000_ActivityLogs'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([migration_id], [product_version])
    VALUES (N'20261126130000_ActivityLogs', N'10.0.13');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130074307_KbDiscussionBoard'
)
BEGIN
    ALTER TABLE [tickets] ADD [kb_article_id] uniqueidentifier NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130074307_KbDiscussionBoard'
)
BEGIN
    ALTER TABLE [kb_articles] ADD [comment_count] int NOT NULL DEFAULT 0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130074307_KbDiscussionBoard'
)
BEGIN
    ALTER TABLE [kb_articles] ADD [common_issue_id] uniqueidentifier NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130074307_KbDiscussionBoard'
)
BEGIN
    ALTER TABLE [kb_articles] ADD [occurrence_count] int NOT NULL DEFAULT 0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130074307_KbDiscussionBoard'
)
BEGIN
    ALTER TABLE [kb_articles] ADD [solution_count] int NOT NULL DEFAULT 0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130074307_KbDiscussionBoard'
)
BEGIN
    CREATE TABLE [kb_solutions] (
        [id] uniqueidentifier NOT NULL,
        [article_id] uniqueidentifier NOT NULL,
        [body] nvarchar(max) NOT NULL,
        [author_id] uniqueidentifier NOT NULL,
        [up_count] int NOT NULL,
        [down_count] int NOT NULL,
        [created_at] datetime2 NOT NULL,
        [updated_at] datetime2 NULL,
        CONSTRAINT [pk_kb_solutions] PRIMARY KEY ([id]),
        CONSTRAINT [fk_kb_solutions_kb_articles_article_id] FOREIGN KEY ([article_id]) REFERENCES [kb_articles] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_kb_solutions_users_author_id] FOREIGN KEY ([author_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130074307_KbDiscussionBoard'
)
BEGIN
    CREATE TABLE [kb_comments] (
        [id] uniqueidentifier NOT NULL,
        [article_id] uniqueidentifier NOT NULL,
        [solution_id] uniqueidentifier NULL,
        [user_id] uniqueidentifier NOT NULL,
        [body] nvarchar(1000) NOT NULL,
        [created_at] datetime2 NOT NULL,
        CONSTRAINT [pk_kb_comments] PRIMARY KEY ([id]),
        CONSTRAINT [fk_kb_comments_kb_articles_article_id] FOREIGN KEY ([article_id]) REFERENCES [kb_articles] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_kb_comments_kb_solutions_solution_id] FOREIGN KEY ([solution_id]) REFERENCES [kb_solutions] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [fk_kb_comments_users_user_id] FOREIGN KEY ([user_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130074307_KbDiscussionBoard'
)
BEGIN
    CREATE TABLE [kb_solution_votes] (
        [id] uniqueidentifier NOT NULL,
        [solution_id] uniqueidentifier NOT NULL,
        [user_id] uniqueidentifier NOT NULL,
        [is_up] bit NOT NULL,
        [created_at] datetime2 NOT NULL,
        CONSTRAINT [pk_kb_solution_votes] PRIMARY KEY ([id]),
        CONSTRAINT [fk_kb_solution_votes_kb_solutions_solution_id] FOREIGN KEY ([solution_id]) REFERENCES [kb_solutions] ([id]) ON DELETE CASCADE,
        CONSTRAINT [fk_kb_solution_votes_users_user_id] FOREIGN KEY ([user_id]) REFERENCES [users] ([id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130074307_KbDiscussionBoard'
)
BEGIN
    EXEC(N'CREATE INDEX [ix_tickets_kb_article_id] ON [tickets] ([kb_article_id]) WHERE [kb_article_id] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130074307_KbDiscussionBoard'
)
BEGIN
    CREATE INDEX [ix_kb_articles_common_issue_id] ON [kb_articles] ([common_issue_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130074307_KbDiscussionBoard'
)
BEGIN
    CREATE INDEX [ix_kb_comments_article_id_created_at] ON [kb_comments] ([article_id], [created_at]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130074307_KbDiscussionBoard'
)
BEGIN
    CREATE INDEX [ix_kb_comments_solution_id] ON [kb_comments] ([solution_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130074307_KbDiscussionBoard'
)
BEGIN
    CREATE INDEX [ix_kb_comments_user_id_created_at] ON [kb_comments] ([user_id], [created_at]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130074307_KbDiscussionBoard'
)
BEGIN
    CREATE UNIQUE INDEX [ix_kb_solution_votes_solution_id_user_id] ON [kb_solution_votes] ([solution_id], [user_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130074307_KbDiscussionBoard'
)
BEGIN
    CREATE INDEX [ix_kb_solution_votes_user_id] ON [kb_solution_votes] ([user_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130074307_KbDiscussionBoard'
)
BEGIN
    CREATE INDEX [ix_kb_solutions_article_id] ON [kb_solutions] ([article_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130074307_KbDiscussionBoard'
)
BEGIN
    CREATE INDEX [ix_kb_solutions_author_id] ON [kb_solutions] ([author_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130074307_KbDiscussionBoard'
)
BEGIN
    ALTER TABLE [kb_articles] ADD CONSTRAINT [fk_kb_articles_common_issues_common_issue_id] FOREIGN KEY ([common_issue_id]) REFERENCES [common_issues] ([id]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130074307_KbDiscussionBoard'
)
BEGIN
    ALTER TABLE [tickets] ADD CONSTRAINT [fk_tickets_kb_articles_kb_article_id] FOREIGN KEY ([kb_article_id]) REFERENCES [kb_articles] ([id]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130074307_KbDiscussionBoard'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([migration_id], [product_version])
    VALUES (N'20261130074307_KbDiscussionBoard', N'10.0.13');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130105402_TypicalPriority'
)
BEGIN
    ALTER TABLE [kb_articles] ADD [priority_id] uniqueidentifier NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130105402_TypicalPriority'
)
BEGIN
    ALTER TABLE [common_issues] ADD [priority_id] uniqueidentifier NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130105402_TypicalPriority'
)
BEGIN
    CREATE INDEX [ix_kb_articles_priority_id] ON [kb_articles] ([priority_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130105402_TypicalPriority'
)
BEGIN
    CREATE INDEX [ix_common_issues_priority_id] ON [common_issues] ([priority_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130105402_TypicalPriority'
)
BEGIN
    ALTER TABLE [common_issues] ADD CONSTRAINT [fk_common_issues_priorities_priority_id] FOREIGN KEY ([priority_id]) REFERENCES [priorities] ([id]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130105402_TypicalPriority'
)
BEGIN
    ALTER TABLE [kb_articles] ADD CONSTRAINT [fk_kb_articles_priorities_priority_id] FOREIGN KEY ([priority_id]) REFERENCES [priorities] ([id]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261130105402_TypicalPriority'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([migration_id], [product_version])
    VALUES (N'20261130105402_TypicalPriority', N'10.0.13');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261222090000_RequestedOrganization'
)
BEGIN
    ALTER TABLE [users] ADD [requested_organization] nvarchar(150) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [migration_id] = N'20261222090000_RequestedOrganization'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([migration_id], [product_version])
    VALUES (N'20261222090000_RequestedOrganization', N'10.0.13');
END;

COMMIT;
GO

