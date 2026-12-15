const STATUS_LABEL: Record<string, string> = {
  draft: 'Draft', open: 'Open', partially_paid: 'Partially paid', paid: 'Paid', void: 'Void',
}

export function BillStatusBadge({ status, overdue }: { status: string; overdue?: boolean }) {
  const label = overdue ? 'Overdue' : STATUS_LABEL[status] ?? status
  const tone = overdue ? 'danger' : status === 'paid' ? 'success' : status === 'void' ? 'muted' : status === 'draft' ? 'info' : 'warning'
  return <span className={`badge badge-${tone}`}>{label}</span>
}
