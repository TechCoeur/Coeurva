/** Formats centavos as a compact PHP string: ₱1.2k, ₱50k, ₱1.2M */
export function formatCurrency(centavos: number): string {
  const pesos = centavos / 100
  if (pesos >= 1_000_000) return `₱${(pesos / 1_000_000).toFixed(1).replace(/\.0$/, '')}M`
  if (pesos >= 1_000) return `₱${(pesos / 1_000).toFixed(1).replace(/\.0$/, '')}k`
  return `₱${pesos.toLocaleString('en-PH', { minimumFractionDigits: 0, maximumFractionDigits: 0 })}`
}

/** Formats centavos as a full PHP currency string: ₱125,000 */
export function formatCurrencyFull(centavos: number): string {
  return '₱' + (centavos / 100).toLocaleString('en-PH', { minimumFractionDigits: 0, maximumFractionDigits: 0 })
}
