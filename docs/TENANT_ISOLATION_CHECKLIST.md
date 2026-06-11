# Tenant Isolation Checklist

Two-layer enforcement model:

1. **Primary** — every Dapper query in the .NET API must include `AND tenant_id = @TenantId`.
   The service-role connection bypasses Supabase RLS, so this layer is the real gate.
2. **Secondary** — Supabase RLS policies (`008_rls_policies.sql`) defend against direct
   Supabase client access and act as a backstop for any missed Dapper filter.

---

## Review checklist (run before merging any PR that touches a repository or controller)

### For every Dapper SELECT

- [ ] `WHERE tenant_id = @TenantId` (or `WHERE id = @TenantId` on the `tenants` table itself)
- [ ] If the table has `is_deleted`, add `AND is_deleted = false` unless the query intentionally reads soft-deleted rows
- [ ] If the query accepts a sub-account scope, add `AND (sub_account_id = @SubAccountId OR sub_account_id IS NULL)` when `TenantContext.ActiveSubAccountId` is set

### For every Dapper INSERT

- [ ] `tenant_id` is always populated from `@TenantId` (never from user input)
- [ ] `sub_account_id` (if present) is validated to belong to this tenant before use — the `TenantMiddleware` validates the `X-Sub-Account-ID` header, so use `TenantContext.ActiveSubAccountId` directly

### For every Dapper UPDATE / soft-DELETE

- [ ] `WHERE id = @Id AND tenant_id = @TenantId` — never update by id alone
- [ ] Confirm the entity was loaded under the same tenant context before applying the update

### For EF Core queries (AppDbContext)

- [ ] Relies on global query filters in `AppDbContext`: `TenantedEntity` filtered by `TenantId`, `SoftDeletableEntity` additionally filtered by `is_deleted = false`
- [ ] Never use `.IgnoreQueryFilters()` unless you have a documented reason (e.g. admin tooling, chain verification)

### Dynamic SQL (ChainHashService)

- [ ] Table name is from an allowlist (currently `invoices`, `journal_entries`) — never interpolate user-supplied strings
- [ ] `WHERE tenant_id = @TenantId` present

---

## Audited query inventory

| File | Method | tenant_id filter | Notes |
|------|--------|-----------------|-------|
| `Repositories/InvoiceRepository.cs` | InsertAsync | ✅ from TenantContext | |
| `Repositories/InvoiceRepository.cs` | GetByIdAsync | ✅ AND tenant_id = @TenantId | |
| `Repositories/InvoiceRepository.cs` | GetAllAsync | ✅ AND tenant_id = @TenantId | sub-account scoped |
| `Repositories/InvoiceRepository.cs` | UpdateAsync | ✅ AND tenant_id = @TenantId | |
| `Repositories/InvoiceRepository.cs` | SoftDeleteAsync | ✅ AND tenant_id = @TenantId | |
| `Repositories/JournalEntryRepository.cs` | InsertAsync | ✅ from TenantContext | |
| `Repositories/JournalEntryRepository.cs` | GetAllAsync | ✅ AND tenant_id = @TenantId | sub-account scoped |
| `Repositories/JournalEntryRepository.cs` | SoftDeleteAsync | ✅ AND tenant_id = @TenantId | |
| `Repositories/ExpenseRecordRepository.cs` | InsertAsync | ✅ from TenantContext | |
| `Repositories/ExpenseRecordRepository.cs` | GetAllAsync | ✅ AND tenant_id = @TenantId | sub-account scoped |
| `Repositories/ExpenseRecordRepository.cs` | SoftDeleteAsync | ✅ AND tenant_id = @TenantId | |
| `Repositories/PaymentRepository.cs` | InsertAsync | ✅ from TenantContext | |
| `Repositories/PaymentRepository.cs` | GetAllAsync | ✅ AND tenant_id = @TenantId | sub-account scoped |
| `Repositories/PaymentRepository.cs` | SoftDeleteAsync | ✅ AND tenant_id = @TenantId | |
| `Repositories/ChartOfAccountRepository.cs` | InsertAsync | ✅ from TenantContext | |
| `Repositories/ChartOfAccountRepository.cs` | GetAllAsync | ✅ AND tenant_id = @TenantId | sub-account scoped |
| `Repositories/ChartOfAccountRepository.cs` | SoftDeleteAsync | ✅ AND tenant_id = @TenantId | |
| `Repositories/SettingsRepository.cs` | GetProfileAsync | ✅ WHERE id = @Id (tenant row) | @Id = TenantContext.TenantId |
| `Repositories/SettingsRepository.cs` | UpdateProfileAsync | ✅ WHERE id = @Id AND ... | |
| `Repositories/SettingsRepository.cs` | UpdateLogoUrlAsync | ✅ WHERE id = @Id | |
| `Services/AuditService.cs` | LogAsync | ✅ @TenantId in INSERT | |
| `Services/ChainHashService.cs` | VerifyChainAsync | ✅ WHERE tenant_id = @TenantId | table name from allowlist |
| `Services/AuthService.cs` | RegisterAsync | N/A — creates new tenant | |
| `Controllers/ReportsController.cs` | QueryPLLinesAsync | ✅ WHERE jel.tenant_id = @TenantId | intentionally cross-sub-account for P&L |
| `Controllers/OnboardingController.cs` | UpdateTenant | ✅ WHERE owner_id = @OwnerId | owner_id sourced from JWT sub |
| `Controllers/OnboardingController.cs` | CreateInvites | ✅ @TenantId in bulk INSERT | |

---

## Known intentional exceptions

| Query | Reason |
|-------|--------|
| `ReportsController.QueryPLLinesAsync` — no sub-account filter | Consolidated P&L intentionally aggregates all sub-accounts for the tenant |
| `AuthService.RegisterAsync` — no tenant filter on INSERT | Creating a new tenant; no existing tenant context |
| `ChainHashService.VerifyChainAsync` — no sub-account filter | Chain verification spans the full tenant to detect tampering |

---

## Adding a new multi-tenant table — checklist

1. Table has a `tenant_id uuid NOT NULL REFERENCES tenants(id)` column
2. EF Core entity extends `TenantedEntity` or `SoftDeletableEntity` (auto-filtered by AppDbContext)
3. Every Dapper query on the table passes the checklist above
4. `ALTER TABLE <table> ENABLE ROW LEVEL SECURITY` in a migration
5. RLS SELECT/INSERT/UPDATE policies added using `public.is_tenant_member(tenant_id)`
6. Entry added to the query inventory table above
