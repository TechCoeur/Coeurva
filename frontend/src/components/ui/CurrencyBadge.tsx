interface Props {
  currency: string
}

/** Small pill showing a currency code, for amounts denominated in a non-default currency. */
export function CurrencyBadge({ currency }: Props) {
  if (currency === 'PHP') return null

  return (
    <span
      style={{
        display: 'inline-block',
        padding: '1px 6px',
        borderRadius: 999,
        fontSize: 10,
        fontWeight: 600,
        letterSpacing: 0.3,
        color: '#6366f1',
        background: '#eef2ff',
      }}
    >
      {currency}
    </span>
  )
}
