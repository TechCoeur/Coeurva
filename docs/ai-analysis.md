# AI Analysis (CRVA-98) — architecture, decisions, runbook

## Data flow
`browser → POST /api/ai/ask (SSE) → AiController (tenant from ITenantContext only) → AiAssistant → AiToolbox (read-only, allow-listed, tenant-scoped) → IAiModelClient (Anthropic SDK) → back`.
The API key exists only in server configuration. The model has six read-only tools and no write tools.

## Gate order (every request, before any provider call)
not configured → admin kill switch → plan (Pro/Business/Enterprise, or an unexpired admin override) → tenant consent (Owner grants) → per-user/hour and per-tenant/day limits → monthly token budget.

## Decisions (defaults for the ticket's open questions — need sign-off)
| OQ | Default implemented |
|---|---|
| OQ-105-1 consent/legal | In-product consent screen (Owner-only grant/revoke). Wording is a draft pending legal; no DPA verified. |
| OQ-105-2 client names | Pseudonymised ("Client 1…"); never sent. |
| OQ-105-3 roles | Owner + Accountant (Pro). Viewer/Staff: none. |
| OQ-105-4 retention | Ephemeral: question/answer text is **not stored**. Usage log keeps tokens, tools, latency, cost, outcome. |
| OQ-105-5 pricing | Included in Pro with the limits above; cost estimate logged per request (`ai_usage_log.cost_usd`). |
| OQ-105-6 language | English prompt; the model may answer in the user's language. |

## Known limits
- The model call is request/response per tool turn; the final answer is streamed to the browser in chunks over SSE (not token-by-token from the provider).
- There is no automatic numeric-grounding validator; grounding relies on the prompt plus citations (TC test 8 optional in the ticket).
- Period boundaries in tools are UTC days; the Reports page uses the browser's local day, so figures at month edges can differ by timezone.
- No Support Portal UI yet: use `PUT /api/admin/ai/tenants/{id}` (kill switch) and `GET /api/admin/ai/usage`.

## Runbook
- **Rotate the key:** set the new `ANTHROPIC_API_KEY`, restart the API, then revoke the old key in the Anthropic console.
- **Cost alerts:** query `ai_usage_log` (sum of `cost_usd` by tenant per day); alert when a tenant nears `AI__MonthlyTokenBudgetPerTenant`.
- **Emergency stop:** unset `ANTHROPIC_API_KEY` (all tenants) or use the per-tenant kill switch (immediate).
