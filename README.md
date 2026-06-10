# Coeurva
Multi-tenant financial management platform for MSMEs featuring accounting, invoicing, payments, reporting, and AI-powered financial insights.

## Environment variables

### `COEURVA_ENCRYPTION_KEY`

AES-256-GCM encryption key used by `EncryptionService`. Must be a Base64-encoded 32-byte value.

Generate a new key:

```bash
openssl rand -base64 32
```

Set it in your `.env` or deployment environment before starting the API. The server will throw `InvalidOperationException` at startup if the variable is missing or the decoded key is not exactly 32 bytes.
