import { create } from 'zustand'
import { persist } from 'zustand/middleware'

interface SubAccountStore {
  activeSubAccountId: string | null
  setActiveSubAccount: (id: string | null) => void
}

export const useSubAccountStore = create<SubAccountStore>()(
  persist(
    (set) => ({
      activeSubAccountId: null,
      setActiveSubAccount: (id) => set({ activeSubAccountId: id }),
    }),
    { name: 'coeurva_sub_account' }
  )
)
