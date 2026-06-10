import { useEffect, useRef, useState } from 'react'
import { supabase } from '../../lib/supabase'
import { useNavigate } from 'react-router-dom'

interface Props {
  warningThresholdMs: number
  onStayLoggedIn: () => void
}

export function InactivityWarningModal({ warningThresholdMs, onStayLoggedIn }: Props) {
  const [secondsLeft, setSecondsLeft] = useState(Math.floor(warningThresholdMs / 1000))
  const navigate = useNavigate()
  const primaryBtnRef = useRef<HTMLButtonElement>(null)

  useEffect(() => {
    primaryBtnRef.current?.focus()
  }, [])

  useEffect(() => {
    const interval = setInterval(() => {
      setSecondsLeft(s => Math.max(0, s - 1))
    }, 1000)
    return () => clearInterval(interval)
  }, [])

  const mm = String(Math.floor(secondsLeft / 60)).padStart(2, '0')
  const ss = String(secondsLeft % 60).padStart(2, '0')

  const handleLogOut = async () => {
    await supabase.auth.signOut()
    navigate('/login?reason=inactivity', { replace: true })
  }

  return (
    <div className="modal-backdrop" role="presentation">
      <div
        role="alertdialog"
        aria-modal="true"
        aria-labelledby="inactivity-title"
        aria-describedby="inactivity-desc"
        aria-live="assertive"
        className="modal-box"
        style={{ maxWidth: 420 }}
      >
        <div className="modal-header">
          <h2 id="inactivity-title" className="modal-title">Session expiring soon</h2>
        </div>
        <p id="inactivity-desc" className="modal-body" style={{ textAlign: 'center' }}>
          You've been inactive. Your session will expire in{' '}
          <strong style={{ fontVariantNumeric: 'tabular-nums' }}>{mm}:{ss}</strong>.
        </p>
        <div className="modal-actions">
          <button ref={primaryBtnRef} className="btn btn-primary" onClick={onStayLoggedIn}>
            Stay logged in
          </button>
          <button className="btn btn-secondary" onClick={handleLogOut}>
            Log out now
          </button>
        </div>
      </div>
    </div>
  )
}
