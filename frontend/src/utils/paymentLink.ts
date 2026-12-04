export const PAYABLE_STATUSES = ['sent', 'viewed', 'overdue'] as const

export function paymentLinkFor(invoiceId: string): string {
  const base = (import.meta.env.VITE_APP_URL as string | undefined) || window.location.origin
  return `${base.replace(/\/$/, '')}/pay/${invoiceId}`
}

export async function copyPaymentLink(invoiceId: string): Promise<void> {
  await navigator.clipboard.writeText(paymentLinkFor(invoiceId))
}

/** Native share sheet on mobile; falls back to copying on desktop. Resolves to which path was taken. */
export async function sharePaymentLink(invoiceId: string, title: string): Promise<'shared' | 'copied'> {
  const url = paymentLinkFor(invoiceId)
  if (typeof navigator.share === 'function') {
    try {
      await navigator.share({ title, url })
      return 'shared'
    } catch (err) {
      if ((err as DOMException)?.name === 'AbortError') return 'shared'
    }
  }
  await navigator.clipboard.writeText(url)
  return 'copied'
}
