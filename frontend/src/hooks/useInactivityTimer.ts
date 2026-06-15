import { useCallback, useEffect, useRef, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { supabase } from '../lib/supabase'

const INACTIVITY_LIMIT_MS = 30 * 60 * 1000
const WARNING_THRESHOLD_MS = 2 * 60 * 1000

export function useInactivityTimer() {
  const [showWarning, setShowWarning] = useState(false)
  const navigate = useNavigate()
  const timerRef = useRef<ReturnType<typeof setTimeout> | null>(null)
  const warningTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null)

  const clearTimers = useCallback(() => {
    if (timerRef.current) clearTimeout(timerRef.current)
    if (warningTimerRef.current) clearTimeout(warningTimerRef.current)
  }, [])

  const resetTimer = useCallback(() => {
    clearTimers()
    setShowWarning(false)

    warningTimerRef.current = setTimeout(() => {
      setShowWarning(true)
    }, INACTIVITY_LIMIT_MS - WARNING_THRESHOLD_MS)

    timerRef.current = setTimeout(async () => {
      await supabase.auth.signOut()
      navigate('/login?reason=inactivity', { replace: true })
    }, INACTIVITY_LIMIT_MS)
  }, [clearTimers, navigate])

  const stayLoggedIn = useCallback(() => {
    resetTimer()
  }, [resetTimer])

  useEffect(() => {
    const events = ['mousemove', 'keydown', 'click', 'scroll']
    events.forEach(e => document.addEventListener(e, resetTimer, { passive: true }))
    resetTimer()

    return () => {
      clearTimers()
      events.forEach(e => document.removeEventListener(e, resetTimer))
    }
  }, [resetTimer, clearTimers])

  return { showWarning, stayLoggedIn, warningThresholdMs: WARNING_THRESHOLD_MS }
}
