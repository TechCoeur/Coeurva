import { useEffect, useRef, useState } from 'react'
import { Combobox } from '@headlessui/react'
import { apiClient } from '../../services/apiClient'

export interface SelectableClient {
  id: string
  name: string
  email: string | null
}

interface Props {
  value: SelectableClient | null
  onClientSelect: (client: SelectableClient) => void
  placeholder?: string
}

export function ClientSelector({ value, onClientSelect, placeholder = 'Search clients…' }: Props) {
  const [query, setQuery] = useState('')
  const [results, setResults] = useState<SelectableClient[]>([])
  const debounceRef = useRef<ReturnType<typeof setTimeout> | null>(null)

  useEffect(() => {
    if (debounceRef.current) clearTimeout(debounceRef.current)
    debounceRef.current = setTimeout(async () => {
      try {
        const res = await apiClient.get<{ items: SelectableClient[] }>('/clients', { params: { search: query } })
        setResults(res.data.items)
      } catch {
        setResults([])
      }
    }, 300)
    return () => {
      if (debounceRef.current) clearTimeout(debounceRef.current)
    }
  }, [query])

  return (
    <Combobox value={value} onChange={(client) => client && onClientSelect(client)}>
      <div className="form-input-wrap">
        <Combobox.Input
          className="form-input"
          placeholder={placeholder}
          displayValue={(client: SelectableClient | null) => client?.name ?? ''}
          onChange={(e) => setQuery(e.target.value)}
        />
      </div>
      <Combobox.Options className="combobox-options">
        {results.length === 0 && (
          <div className="combobox-empty">No clients found</div>
        )}
        {results.map((client) => (
          <Combobox.Option key={client.id} value={client} className="combobox-option">
            <span>{client.name}</span>
            {client.email && <span className="combobox-option-sub">{client.email}</span>}
          </Combobox.Option>
        ))}
      </Combobox.Options>
    </Combobox>
  )
}
