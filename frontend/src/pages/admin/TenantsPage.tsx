import { useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { TenantSearch } from '../../components/admin/TenantSearch'
import { OnboardTenantModal } from '../../components/admin/OnboardTenantModal'

export function TenantsPage() {
  const [showOnboard, setShowOnboard] = useState(false)
  const [refreshKey, setRefreshKey] = useState(0)
  const [searchParams] = useSearchParams()
  const initialPlan = searchParams.get('plan')

  return (
    <div>
      <div style={{ display: 'flex', alignItems: 'flex-start', justifyContent: 'space-between', marginBottom: 24 }}>
        <div>
          <h1 className="text-xl font-semibold text-[#1C2A4A] font-['Quicksand'] mb-1">Coeurva Tenants</h1>
          <p className="text-sm text-slate-500">Search and inspect all tenant accounts on the platform.</p>
        </div>
        <button
          className="admin-onboard-btn"
          onClick={() => setShowOnboard(true)}
        >
          <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
            <line x1="12" y1="5" x2="12" y2="19"/><line x1="5" y1="12" x2="19" y2="12"/>
          </svg>
          Onboard Tenant
        </button>
      </div>

      <TenantSearch key={refreshKey} initialPlan={initialPlan} />

      {showOnboard && (
        <OnboardTenantModal
          onClose={() => setShowOnboard(false)}
          onSuccess={() => setRefreshKey(k => k + 1)}
        />
      )}
    </div>
  )
}
