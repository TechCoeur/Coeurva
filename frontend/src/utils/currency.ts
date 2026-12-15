export const CURRENCY_SYMBOLS: Record<string, string> = {
  PHP: '₱',
  USD: '$',
  EUR: '€',
  GBP: '£',
  SGD: 'S$',
  AUD: 'A$',
}

const CURRENCY_LOCALES: Record<string, string> = {
  PHP: 'en-PH',
  USD: 'en-US',
  EUR: 'de-DE',
  GBP: 'en-GB',
  SGD: 'en-SG',
  AUD: 'en-AU',
}

export const CURRENCY_NAMES: Record<string, string> = {
  PHP: 'Philippine Peso',
  USD: 'US Dollar',
  EUR: 'Euro',
  GBP: 'British Pound',
  SGD: 'Singapore Dollar',
  AUD: 'Australian Dollar',
}

/** Renders a currency as "CODE — Name", e.g. getCurrencyLabel('PHP') → 'PHP — Philippine Peso' */
export function getCurrencyLabel(currency: string): string {
  const name = CURRENCY_NAMES[currency] ?? currency
  return `${currency} — ${name}`
}

/** Formats centavos as a currency string, e.g. formatCurrency(12500, 'USD') → '$125.00' */
export function formatCurrency(centavos: number, currency: string): string {
  const amount = centavos / 100
  const locale = CURRENCY_LOCALES[currency] ?? 'en-PH'
  const formatted = new Intl.NumberFormat(locale, {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  }).format(amount)
  const symbol = CURRENCY_SYMBOLS[currency] ?? `${currency} `
  return `${symbol}${formatted}`
}

/** Formats centavos as a compact PHP string: ₱1.2k, ₱50k, ₱1.2M */
export function formatCurrencyCompact(centavos: number): string {
  const pesos = centavos / 100
  if (pesos >= 1_000_000) return `₱${(pesos / 1_000_000).toFixed(1).replace(/\.0$/, '')}M`
  if (pesos >= 1_000) return `₱${(pesos / 1_000).toFixed(1).replace(/\.0$/, '')}k`
  return `₱${pesos.toLocaleString('en-PH', { minimumFractionDigits: 0, maximumFractionDigits: 0 })}`
}

/** Formats centavos as a full PHP currency string: ₱125,000 */
export function formatCurrencyFull(centavos: number): string {
  return '₱' + (centavos / 100).toLocaleString('en-PH', { minimumFractionDigits: 0, maximumFractionDigits: 0 })
}

/** Converts a centavos amount in `currency` to PHP centavos using a code→PHP-rate map. */
export function convertToPhp(centavos: number, currency: string, rates: Record<string, number>): number {
  const rate = rates[currency] ?? 1
  return Math.round(centavos * rate)
}

/** Like formatCurrency but puts the minus sign before the symbol: -₱1,250.00 (negatives are clearly marked). */
export function formatSignedCurrency(centavos: number, currency: string): string {
  const formatted = formatCurrency(Math.abs(centavos), currency)
  return centavos < 0 ? `-${formatted}` : formatted
}
