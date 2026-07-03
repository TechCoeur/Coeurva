import { useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { apiClient } from '../../services/apiClient'

const schema = z.object({
  name: z.string().min(1, 'Name is required'),
  email: z.string().email('Invalid email').optional().or(z.literal('')),
  phone: z.string().optional(),
  address: z.string().optional(),
  tin: z.string().optional(),
  notes: z.string().optional(),
})

type FormValues = z.infer<typeof schema>

export interface ClientFormValues {
  id?: string
  name: string
  email?: string | null
  phone?: string | null
  address?: string | null
  tin?: string | null
  notes?: string | null
}

interface Props {
  client: ClientFormValues | null
  onClose: () => void
  onSaved: () => void
}

export function ClientFormPanel({ client, onClose, onSaved }: Props) {
  const isEdit = Boolean(client?.id)

  const { register, handleSubmit, formState: { errors, isSubmitting } } = useForm<FormValues>({
    resolver: zodResolver(schema),
    defaultValues: {
      name: client?.name ?? '',
      email: client?.email ?? '',
      phone: client?.phone ?? '',
      address: client?.address ?? '',
      tin: client?.tin ?? '',
      notes: client?.notes ?? '',
    },
  })

  const onSubmit = async (values: FormValues) => {
    const payload = {
      name: values.name,
      email: values.email || null,
      phone: values.phone || null,
      address: values.address || null,
      tin: values.tin || null,
      notes: values.notes || null,
    }

    if (isEdit) {
      await apiClient.patch(`/clients/${client!.id}`, payload)
    } else {
      await apiClient.post('/clients', payload)
    }
    onSaved()
    onClose()
  }

  return (
    <div className="slideover-overlay" onClick={() => !isSubmitting && onClose()}>
      <div className="slideover-panel" onClick={(e) => e.stopPropagation()}>
        <div className="slideover-header">
          <div className="slideover-title">{isEdit ? 'Edit Client' : 'New Client'}</div>
          <button className="modal-close" disabled={isSubmitting} onClick={onClose}>×</button>
        </div>

        <form onSubmit={handleSubmit(onSubmit)} className="slideover-body">
          <div className="form-group">
            <label className="form-label">Name</label>
            <input className="form-input" {...register('name')} />
            {errors.name && <div className="form-error">{errors.name.message}</div>}
          </div>

          <div className="form-group">
            <label className="form-label">Email</label>
            <input type="email" className="form-input" {...register('email')} />
            {errors.email && <div className="form-error">{errors.email.message}</div>}
          </div>

          <div className="form-group">
            <label className="form-label">Phone</label>
            <input className="form-input" {...register('phone')} />
          </div>

          <div className="form-group">
            <label className="form-label">Address</label>
            <input className="form-input" {...register('address')} />
          </div>

          <div className="form-group">
            <label className="form-label">TIN</label>
            <input className="form-input" {...register('tin')} />
          </div>

          <div className="form-group">
            <label className="form-label">Notes</label>
            <textarea className="form-input" rows={4} {...register('notes')} />
          </div>

          <div style={{ display: 'flex', gap: 8, marginTop: 8 }}>
            <button type="submit" className="btn btn-primary" disabled={isSubmitting}>
              {isSubmitting ? 'Saving…' : 'Save'}
            </button>
            <button type="button" className="btn btn-ghost" onClick={onClose} disabled={isSubmitting}>
              Cancel
            </button>
          </div>
        </form>
      </div>
    </div>
  )
}
