export function AuthBrand() {
  return (
    <div className="auth-brand">
      <div className="auth-brand-blob" style={{ width: 300, height: 300, right: -80, bottom: -80 }} />
      <div className="auth-brand-blob" style={{ width: 180, height: 180, left: -50, top: -50, opacity: 0.04 }} />
      <div className="auth-brand-content">
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 160 148" fill="none" style={{ width: 160, height: 148 }}>
          <defs>
            <linearGradient id="lgBrand" x1="0%" y1="0%" x2="100%" y2="0%">
              <stop offset="0%" stopColor="#5B8FCC"/>
              <stop offset="100%" stopColor="#3DB872"/>
            </linearGradient>
          </defs>
          <line x1="18" y1="130" x2="18" y2="10" stroke="rgba(255,255,255,0.2)" strokeWidth="1" strokeLinecap="round"/>
          <polyline points="18,10 14,18 22,18" fill="none" stroke="rgba(255,255,255,0.2)" strokeWidth="1" strokeLinecap="round" strokeLinejoin="round"/>
          <line x1="18" y1="130" x2="152" y2="130" stroke="rgba(255,255,255,0.2)" strokeWidth="1" strokeLinecap="round"/>
          <polyline points="152,130 145,126 145,134" fill="none" stroke="rgba(255,255,255,0.2)" strokeWidth="1" strokeLinecap="round" strokeLinejoin="round"/>
          <polyline points="18,44 45,18 73,88 90,45 113,100 140,38" fill="none" stroke="url(#lgBrand)" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round"/>
          <path d="M140.86,28.94 L136.36,38.44 L145.36,38.44 Z" fill="#3DB872"/>
        </svg>
        <span className="auth-brand-wordmark">Coeurva</span>
        <div className="auth-brand-tagline">Finance that flows. Business that grows.</div>
        <div className="auth-brand-byline">By TechCoeur</div>
        <div className="auth-brand-features">
          <div className="auth-feature">
            <div className="auth-feature-icon" style={{ background: 'rgba(26,122,72,0.15)' }}>
              <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="#3DB872" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round"><path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/></svg>
            </div>
            <div>
              <div className="auth-feature-title">Invoicing & payments</div>
              <div className="auth-feature-sub">GCash, Maya, cards, and bank transfer</div>
            </div>
          </div>
          <div className="auth-feature">
            <div className="auth-feature-icon" style={{ background: 'rgba(91,143,204,0.15)' }}>
              <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="#5B8FCC" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round"><line x1="18" y1="20" x2="18" y2="10"/><line x1="12" y1="20" x2="12" y2="4"/><line x1="6" y1="20" x2="6" y2="14"/></svg>
            </div>
            <div>
              <div className="auth-feature-title">Financial reporting</div>
              <div className="auth-feature-sub">P&L, balance sheet, cash flow, BIR</div>
            </div>
          </div>
          <div className="auth-feature">
            <div className="auth-feature-icon" style={{ background: 'rgba(175,169,236,0.15)' }}>
              <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="#AFA9EC" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round"><path d="M9 3H5a2 2 0 0 0-2 2v4m6-6h10a2 2 0 0 1 2 2v4M9 3v18m0 0h10a2 2 0 0 0 2-2v-4M9 21H5a2 2 0 0 1-2-2v-4m0 0h18"/></svg>
            </div>
            <div>
              <div className="auth-feature-title">AI financial analysis</div>
              <div className="auth-feature-sub">Cash flow forecasts & business health score</div>
            </div>
          </div>
          <div className="auth-feature">
            <div className="auth-feature-icon" style={{ background: 'rgba(255,255,255,0.08)' }}>
              <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="rgba(255,255,255,0.5)" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round"><path d="M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/><path d="M23 21v-2a4 4 0 0 0-3-3.87"/><path d="M16 3.13a4 4 0 0 1 0 7.75"/></svg>
            </div>
            <div>
              <div className="auth-feature-title">Multi-user & multi-currency</div>
              <div className="auth-feature-sub">PHP, USD, SGD, AUD, EUR, GBP</div>
            </div>
          </div>
        </div>
      </div>
    </div>
  )
}
