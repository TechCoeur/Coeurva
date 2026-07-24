import { useMemo } from 'react'
import {
  ResponsiveContainer,
  BarChart,
  Bar,
  XAxis,
  YAxis,
  Tooltip,
  Cell,
} from 'recharts'
import { format, parseISO } from 'date-fns'
import { formatCurrencyCompact, formatCurrencyFull } from '../../utils/currency'

interface RevenueTrendPoint {
  month: string
  revenueCentavos: number
}

interface Props {
  data: RevenueTrendPoint[]
  loading?: boolean
}

function useVisibleData(data: RevenueTrendPoint[]) {
  return useMemo(() => {
    if (typeof window !== 'undefined' && window.innerWidth < 640) {
      return data.slice(-6)
    }
    return data
  }, [data])
}

function CustomTooltip({ active, payload }: { active?: boolean; payload?: { payload: RevenueTrendPoint }[] }) {
  if (!active || !payload?.length) return null
  const { month, revenueCentavos } = payload[0].payload
  const label = format(parseISO(`${month}-01`), 'MMMM yyyy')
  return (
    <div style={{
      background: '#fff',
      border: '1px solid #e5e7eb',
      borderRadius: 6,
      padding: '8px 12px',
      fontSize: 12,
      lineHeight: '1.5',
      boxShadow: '0 1px 4px rgba(0,0,0,0.08)',
    }}>
      <div style={{ fontWeight: 600, marginBottom: 2 }}>{label}</div>
      <div style={{ color: '#4f46e5' }}>{formatCurrencyFull(revenueCentavos)}</div>
    </div>
  )
}

const SKELETON_HEIGHTS = [60, 80, 45, 90, 70]

function SkeletonChart() {
  return (
    <div style={{ display: 'flex', alignItems: 'flex-end', gap: 12, height: 180, padding: '0 4px' }}>
      {SKELETON_HEIGHTS.map((h, i) => (
        <div key={i} style={{ flex: 1, display: 'flex', flexDirection: 'column', alignItems: 'center', gap: 4 }}>
          <div
            style={{
              width: '100%',
              height: h,
              borderRadius: 4,
              background: '#e5e7eb',
              animation: 'pulse 1.5s ease-in-out infinite',
            }}
          />
          <div style={{ width: 28, height: 10, borderRadius: 3, background: '#e5e7eb' }} />
        </div>
      ))}
    </div>
  )
}

export function RevenueChart({ data, loading }: Props) {
  const visible = useVisibleData(data)
  const allZero = visible.every(p => p.revenueCentavos === 0)

  if (loading) return <SkeletonChart />

  if (allZero) {
    return (
      <div
        aria-label="Monthly revenue for the past 12 months"
        style={{ display: 'flex', alignItems: 'center', justifyContent: 'center', height: 180, color: 'var(--muted)', fontSize: 13 }}
      >
        No revenue data yet
      </div>
    )
  }

  return (
    <div aria-label="Monthly revenue for the past 12 months" style={{ width: '100%', height: 180 }}>
      <ResponsiveContainer width="100%" height="100%">
        <BarChart data={visible} margin={{ top: 4, right: 4, left: 0, bottom: 0 }}>
          <XAxis
            dataKey="month"
            tickLine={false}
            axisLine={false}
            tick={{ fontSize: 11, fill: '#6b7280' }}
            tickFormatter={(v: string) => format(parseISO(`${v}-01`), 'MMM yy')}
          />
          <YAxis
            tickLine={false}
            axisLine={false}
            tick={{ fontSize: 11, fill: '#6b7280' }}
            tickFormatter={(v: number) => formatCurrencyCompact(v * 100)}
            width={48}
          />
          <Tooltip content={<CustomTooltip />} cursor={{ fill: '#f3f4f6' }} />
          <Bar dataKey="revenueCentavos" radius={[3, 3, 0, 0]}>
            {visible.map((entry) => (
              <Cell key={entry.month} fill="#4f46e5" />
            ))}
          </Bar>
        </BarChart>
      </ResponsiveContainer>
    </div>
  )
}
