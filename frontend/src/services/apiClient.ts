import axios from 'axios'
import { supabase } from '../lib/supabase'
import { useSubAccountStore } from '../stores/subAccountStore'

export const apiClient = axios.create({
  baseURL: import.meta.env.VITE_API_URL,
})

apiClient.interceptors.request.use(async (config) => {
  // getUser() validates the token against the Supabase server and triggers a
  // silent refresh if the access token is expired, unlike getSession() which
  // returns the cached (possibly stale) session without refreshing.
  const { data: { session } } = await supabase.auth.getSession()
  const isExpired = session && session.expires_at
    ? session.expires_at * 1000 < Date.now()
    : false

  const activeSession = isExpired
    ? (await supabase.auth.refreshSession()).data.session
    : session

  if (activeSession) {
    config.headers.Authorization = `Bearer ${activeSession.access_token}`
  }

  const slug = localStorage.getItem('coeurva_tenant')
  if (slug) {
    try {
      const parsed = JSON.parse(slug) as { slug: string }
      config.headers['X-Tenant-Slug'] = parsed.slug
    } catch {
      // ignore malformed cache
    }
  }

  const subAccountId = useSubAccountStore.getState().activeSubAccountId
  if (subAccountId) {
    config.headers['X-Sub-Account-ID'] = subAccountId
  }

  return config
})
