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

### AI Analysis (CRVA-98)

| Variable | Purpose |
|---|---|
| `ANTHROPIC_API_KEY` | Server-side only. When unset, AI Analysis reports "not configured" and no request is ever made. |
| `AI__Model` | Model id (default `claude-sonnet-5-5`). |
| `AI__PerUserPerHour` / `AI__PerTenantPerDay` / `AI__MonthlyTokenBudgetPerTenant` | Rate limits and monthly token budget (defaults 20 / 200 / 2,000,000). |

See [docs/ai-analysis.md](docs/ai-analysis.md) for architecture, privacy rules and the key-rotation / cost-alert runbook.
