import { useEffect } from 'react'
import { useParams } from 'react-router-dom'
import axios from 'axios'

export function PayInvoicePage() {
  const { id } = useParams<{ id: string }>()

  useEffect(() => {
    if (!id) return

    axios.patch(`${import.meta.env.VITE_API_URL}/invoices/${id}/viewed`).catch(() => {
      // Best-effort — a failed view ping shouldn't block the client from seeing the invoice.
    })
  }, [id])

  return (
    <div className="pay-invoice-page">
      <p>Loading invoice…</p>
    </div>
  )
}
