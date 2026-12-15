# PII Fields Inventory

All columns listed here are encrypted at rest using AES-256-GCM via `EncryptionService` (SEC-001).
The .NET model property is annotated with `[Pii]`. The PostgreSQL column is typed `TEXT` (no length
constraint) because Base64-encoded ciphertext is longer than the original plaintext.

`PiiMapper<T>` applies `Encrypt` before every Dapper INSERT/UPDATE and `Decrypt` after every SELECT.

## `tenants`

| Column | .NET Property | Sensitivity |
|--------|--------------|-------------|
| `tin`  | `Tenant.Tin` | Tax Identification Number — legal/financial identifier for the business |

## `contacts`

| Column               | .NET Property              | Sensitivity |
|----------------------|---------------------------|-------------|
| `phone`              | `Contact.Phone`           | Direct contact info; can identify/reach an individual |
| `government_id`      | `Contact.GovernmentId`    | National ID number (SSS, PhilHealth, passport, driver's licence) |
| `bank_account_number`| `Contact.BankAccountNumber` | Financial account number; fraud risk if exposed |

## Encryption details

- **Algorithm:** AES-256-GCM with a random 12-byte nonce per value
- **Key:** `COEURVA_ENCRYPTION_KEY` environment variable — Base64-encoded 32 bytes
- **Storage format:** `Base64(nonce[12] + tag[16] + ciphertext[n])`
- **Authenticity:** GCM authentication tag detects tampering; `Decrypt` throws on mismatch

## Adding a new PII field

1. Annotate the model property with `[Pii]`.
2. In the EF configuration, call `.HasColumnType("text")` — **never** set a `HasMaxLength`.
3. Document the column in this file.
4. `PiiMapper<T>` picks it up automatically via reflection — no code changes needed.

## AI Analysis allow-list (CRVA-98)

The AI tool layer (`backend/Services/Ai/AiToolbox.cs`) sends only: period labels, account **names**, aggregate amounts (centavos), invoice status counts, AR-aging bucket totals, and client revenue ranked under anonymised labels ("Client 1…").
It never sends any `[Pii]` field, client/contact names, phones, emails, TINs, bank numbers, invoice descriptions, notes or gateway credentials. Raw client rows are not even selected (`AiDataSource.GetClientRevenueAsync`). A captured-payload test (`tests/AiAnalysisBddTests.cs`) enforces this.

## Vendors (CRVA-99)

| Column | Entity | Notes |
|---|---|---|
| `vendors.tin` | Vendor TIN | Encrypted with `IEncryptionService` (AES-256-GCM); API returns masked (`••••1234`); blank on update keeps the stored value |
| `vendors.bank_account_number` | Vendor bank account | Encrypted; masked in API; never in audit snapshots or logs |
