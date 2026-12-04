import { Link, useParams } from 'react-router-dom'

export function PaymentSuccess() {
  const { invoiceId } = useParams<{ invoiceId: string }>()
  return (
    <div className="pay-invoice-page">
      <div className="card" style={{ maxWidth: 480, margin: '40px auto', textAlign: 'center' }}>
        <div className="page-title">Payment received! Thank you.</div>
        {invoiceId && (
          <p style={{ marginTop: 16 }}>
            <Link to={`/pay/${invoiceId}`}>View invoice</Link>
          </p>
        )}
      </div>
    </div>
  )
}
