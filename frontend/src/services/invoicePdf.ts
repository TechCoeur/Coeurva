import { apiClient } from './apiClient'

export async function downloadInvoicePdf(invoiceId: string, invoiceNumber: string) {
  const res = await apiClient.get(`/invoices/${invoiceId}/pdf`, { responseType: 'blob' })
  const url = window.URL.createObjectURL(res.data as Blob)
  const a = document.createElement('a')
  a.href = url
  a.download = `${invoiceNumber}.pdf`
  document.body.appendChild(a)
  a.click()
  a.remove()
  window.URL.revokeObjectURL(url)
}
