import { useEffect, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { supabase } from '../lib/supabase'
import type { User } from '@supabase/supabase-js'

export function DashboardPage() {
  const navigate = useNavigate()
  const [user, setUser] = useState<User | null>(null)

  useEffect(() => {
    supabase.auth.getSession().then(({ data }) => {
      if (!data.session) navigate('/login', { replace: true })
      else setUser(data.session.user)
    })
  }, [navigate])

  const handleSignOut = async () => {
    await supabase.auth.signOut()
    navigate('/login', { replace: true })
  }

  if (!user) return null

  return (
    <div style={{ padding: '40px', maxWidth: '600px', margin: '0 auto' }}>
      <h1>Dashboard</h1>
      <p>Signed in as <strong>{user.email}</strong></p>
      <p style={{ color: '#5f6368', fontSize: '13px' }}>User ID: {user.id}</p>
      <button onClick={handleSignOut} style={{ marginTop: '24px', padding: '8px 16px', cursor: 'pointer' }}>
        Sign out
      </button>
    </div>
  )
}
