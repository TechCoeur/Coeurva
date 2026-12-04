/**
 * Browser-side PayMongo tokenization. Only the PUBLIC key (pk_…) is used here —
 * it can create payment methods but cannot move money. The secret key and all
 * payment-intent calls live on the .NET API.
 */
export type PayMongoMethodType = 'gcash' | 'paymaya' | 'card' | 'dob'

export interface CardDetails {
  number: string
  expMonth: number
  expYear: number
  cvc: string
}

export async function createPaymentMethod(
  type: PayMongoMethodType,
  details?: CardDetails | { bankCode: string },
): Promise<string> {
  const publicKey = import.meta.env.VITE_PAYMONGO_PUBLIC_KEY as string | undefined
  if (!publicKey) throw new Error('Online payments are not configured.')

  const attributes: Record<string, unknown> = { type }
  if (type === 'card' && details && 'number' in details) {
    attributes.details = {
      card_number: details.number.replace(/\s+/g, ''),
      exp_month: details.expMonth,
      exp_year: details.expYear,
      cvc: details.cvc,
    }
  }
  if (type === 'dob' && details && 'bankCode' in details) {
    attributes.details = { bank_code: details.bankCode }
  }

  const res = await fetch('https://api.paymongo.com/v1/payment_methods', {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      Authorization: `Basic ${btoa(`${publicKey}:`)}`,
    },
    body: JSON.stringify({ data: { attributes } }),
  })
  if (!res.ok) throw new Error('Payment method could not be created.')
  const json = (await res.json()) as { data: { id: string } }
  return json.data.id
}
