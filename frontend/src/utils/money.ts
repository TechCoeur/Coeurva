import { formatCurrency } from './currency'

/** Formats a decimal amount (pesos, not centavos) in the given currency. */
export const money = (amount: number, currency = 'PHP') => formatCurrency(Math.round(amount * 100), currency)
export const centavos = (c: number) => formatCurrency(c, 'PHP')
