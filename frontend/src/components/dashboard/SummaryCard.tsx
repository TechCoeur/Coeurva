interface SummaryCardProps {
  label: string
  value: string
  trend?: { direction: 'up' | 'down' | 'neutral'; text: string }
  loading?: boolean
}

export function SummaryCard({ label, value, trend, loading }: SummaryCardProps) {
  return (
    <div className="metric-card">
      <div className="metric-label">{label}</div>
      {loading ? (
        <div className="metric-value" style={{ opacity: 0.4 }}>—</div>
      ) : (
        <div className="metric-value">{value}</div>
      )}
      {trend && (
        <div className={`metric-change ${trend.direction === 'neutral' ? '' : trend.direction}`}>
          {trend.text}
        </div>
      )}
    </div>
  )
}
