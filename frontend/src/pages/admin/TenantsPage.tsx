import { TenantSearch } from '../../components/admin/TenantSearch'

export function TenantsPage() {
  return (
    <div>
      <h1 className="text-xl font-semibold text-[#1C2A4A] font-['Quicksand'] mb-1">Coeurva Tenants</h1>
      <p className="text-sm text-slate-500 mb-6">Search and inspect all tenant accounts on the platform.</p>
      <TenantSearch />
    </div>
  )
}
