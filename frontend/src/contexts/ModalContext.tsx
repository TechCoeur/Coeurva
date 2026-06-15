import { createContext, useCallback, useContext, useState, type ReactNode } from 'react'

type ModalName = 'RecordPayment' | null

interface ModalContextValue {
  activeModal: ModalName
  openModal: (name: NonNullable<ModalName>) => void
  closeModal: () => void
}

const ModalContext = createContext<ModalContextValue | null>(null)

export function ModalProvider({ children }: { children: ReactNode }) {
  const [activeModal, setActiveModal] = useState<ModalName>(null)

  const openModal = useCallback((name: NonNullable<ModalName>) => setActiveModal(name), [])
  const closeModal = useCallback(() => setActiveModal(null), [])

  return (
    <ModalContext.Provider value={{ activeModal, openModal, closeModal }}>
      {children}
    </ModalContext.Provider>
  )
}

// eslint-disable-next-line react-refresh/only-export-components
export function useModal() {
  const ctx = useContext(ModalContext)
  if (!ctx) throw new Error('useModal must be used within ModalProvider')
  return ctx
}
