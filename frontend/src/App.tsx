import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react'
import { Link, Navigate, NavLink, Outlet, Route, Routes, useNavigate } from 'react-router-dom'
import {
  ApiError,
  getMarketDataLogs,
  getMarketDataOverview,
  getMarketDataProviders,
  getNewsArticles,
  getNewsLogs,
  getNewsOverview,
  getNewsProviders,
  getProfile,
  runNewsProvider,
  runMarketDataProvider,
  saveNewsProvider,
  saveMarketDataProvider,
  stopNewsProvider,
  saveMarketInstrument,
  stopMarketDataProvider,
  type MarketDataLog,
  type MarketDataOverview,
  type MarketDataProvider,
  type NewsArticle,
  type NewsOverview,
  type NewsProvider,
  type NewsServiceLog,
  type UserProfile,
} from './api'
import { AuthProvider } from './auth'
import { appConfig } from './config'
import { useAuth } from './useAuth'
import './App.css'

function App() {
  return (
    <AuthProvider>
      <Routes>
        <Route path="/login" element={<AuthPage mode="login" />} />
        <Route path="/signup" element={<AuthPage mode="signup" />} />
        <Route element={<ProtectedLayout />}>
          <Route index element={<Navigate to="/dashboard" replace />} />
          <Route path="/dashboard" element={<DashboardPage />} />
          <Route path="/profile" element={<ProfilePage />} />
          <Route path="/market-data" element={<MarketDataAdminRoute />} />
          <Route path="/news" element={<NewsAdminRoute />} />
        </Route>
        <Route path="*" element={<NotFoundPage />} />
      </Routes>
    </AuthProvider>
  )
}

function AuthPage({ mode }: { mode: 'login' | 'signup' }) {
  const isSignup = mode === 'signup'
  const navigate = useNavigate()
  const { signIn, signUp, isLoading, initializationError, user } = useAuth()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [displayName, setDisplayName] = useState('')
  const [error, setError] = useState('')
  const [isSubmitting, setIsSubmitting] = useState(false)

  if (!isLoading && user) {
    return <Navigate to="/dashboard" replace />
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setError('')
    setIsSubmitting(true)
    try {
      if (isSignup) {
        await signUp(email, password, displayName)
      } else {
        await signIn(email, password)
      }
      navigate('/dashboard', { replace: true })
    } catch (caught) {
      setError(caught instanceof ApiError ? caught.message : 'Something went wrong. Please try again.')
    } finally {
      setIsSubmitting(false)
    }
  }

  return (
    <main className="auth-shell">
      <Link to="/login" className="brand brand-centered">Trading Assistant</Link>
      <section className="auth-card" aria-labelledby="auth-heading">
        <p className="eyebrow">{isSignup ? 'GET STARTED' : 'WELCOME BACK'}</p>
        <h1 id="auth-heading">{isSignup ? 'Create your account' : 'Sign in to your workspace'}</h1>
        <p className="muted">
          {isSignup
            ? 'A calm place to organize your market research.'
            : 'Your research workspace is ready when you are.'}
        </p>
        {initializationError && <p className="form-error" role="status">{initializationError}</p>}
        <form onSubmit={handleSubmit}>
          {isSignup && (
            <label>
              Name <span className="optional">(optional)</span>
              <input
                autoComplete="name"
                maxLength={100}
                onChange={(event) => setDisplayName(event.target.value)}
                value={displayName}
              />
            </label>
          )}
          <label>
            Email
            <input
              autoComplete="email"
              onChange={(event) => setEmail(event.target.value)}
              required
              type="email"
              value={email}
            />
          </label>
          <label>
            Password
            <input
              autoComplete={isSignup ? 'new-password' : 'current-password'}
              minLength={isSignup ? 12 : undefined}
              onChange={(event) => setPassword(event.target.value)}
              required
              type="password"
              value={password}
            />
            {isSignup && (
              <span className="field-note">
                At least 12 characters with upper/lowercase, a number, and a symbol.
              </span>
            )}
          </label>
          {error && <p className="form-error" role="alert">{error}</p>}
          <button className="button button-primary button-full" disabled={isLoading || isSubmitting} type="submit">
            {isSubmitting ? 'Please wait…' : isSignup ? 'Create account' : 'Sign in'}
          </button>
        </form>
        <p className="auth-switch">
          {isSignup ? 'Already have an account?' : 'New to the workspace?'}{' '}
          <Link to={isSignup ? '/login' : '/signup'}>{isSignup ? 'Sign in' : 'Create an account'}</Link>
        </p>
      </section>
      <p className="auth-footnote">
        For research organization only. No trades are placed by this app.
        <span className="auth-version">Version {appConfig.version}</span>
      </p>
    </main>
  )
}

function ProtectedLayout() {
  const { user, isLoading, signOut } = useAuth()
  const navigate = useNavigate()
  const [signOutError, setSignOutError] = useState('')

  if (isLoading) {
    return <main className="loading-state" aria-live="polite">Checking your session…</main>
  }
  if (!user) {
    return <Navigate to="/login" replace />
  }

  async function handleSignOut() {
    setSignOutError('')
    try {
      await signOut()
      navigate('/login', { replace: true })
    } catch {
      setSignOutError('The server could not confirm sign-out. Please try again to revoke this session.')
    }
  }

  return (
    <div className="app-shell">
      <header className="topbar">
        <Link to="/dashboard" className="brand"><span className="brand-mark">T</span> Trading Assistant</Link>
        <nav aria-label="Main navigation">
          <NavLink to="/dashboard">Dashboard</NavLink>
          {user.isMarketDataAdmin && (
            <>
              <NavLink to="/market-data">Market data</NavLink>
              <NavLink to="/news">News ingestion</NavLink>
            </>
          )}
          <NavLink to="/profile">Profile</NavLink>
        </nav>
        <div className="topbar-user">
          <span className="user-email">{user.displayName || user.email}</span>
          <button className="button button-quiet" onClick={handleSignOut} type="button">Sign out</button>
        </div>
      </header>
      {signOutError && <p className="global-error" role="alert">{signOutError}</p>}
      <Outlet />
      <footer className="app-footer">Your research workspace · No financial advice or trading execution</footer>
    </div>
  )
}

function DashboardPage() {
  const { user } = useAuth()
  return (
    <main className="page-content">
      <div className="page-heading">
        <div>
          <p className="eyebrow">OVERVIEW</p>
          <h1>Good to have you here{user?.displayName ? `, ${user.displayName}` : ''}.</h1>
          <p className="muted">Your workspace is ready. Review configured market data services and their latest activity.</p>
        </div>
        <span className="status-pill"><span /> Foundation build</span>
      </div>
      <section className="dashboard-grid" aria-label="Workspace status">
        <article className="status-card">
          <div className="card-icon market-icon" aria-hidden="true">↗</div>
          <p className="eyebrow">MARKET DATA</p>
          <h2>Ingestion service</h2>
          <p className="muted">Configure providers, instruments, and ingestion operations.</p>
          {user?.isMarketDataAdmin
            ? <Link className="text-link" to="/market-data">Open market data dashboard <span aria-hidden="true">→</span></Link>
            : <p className="muted">Market data administration is restricted.</p>}
        </article>
        <article className="status-card">
          <div className="card-icon strategy-icon" aria-hidden="true">◉</div>
          <p className="eyebrow">MARKET NEWS</p>
          <h2>News ingestion</h2>
          <p className="muted">Collect provider-independent market news and review service activity.</p>
          {user?.isMarketDataAdmin
            ? <Link className="text-link" to="/news">Open news dashboard <span aria-hidden="true">→</span></Link>
            : <p className="muted">News administration is restricted.</p>}
        </article>
        <article className="status-card">
          <div className="card-icon strategy-icon" aria-hidden="true">◇</div>
          <p className="eyebrow">STRATEGY WORKSPACE</p>
          <h2>Coming later</h2>
          <p className="muted">Strategy processing will run separately from this web app.</p>
        </article>
        <article className="welcome-card">
          <p className="eyebrow">A THOUGHTFUL START</p>
          <h2>One clear workspace for your research.</h2>
          <p className="muted">This first version focuses on your account and a reliable foundation. No market figures are shown until a data source is connected.</p>
          <Link className="text-link" to="/profile">Review your profile <span aria-hidden="true">→</span></Link>
        </article>
      </section>
      <div className="disclaimer">
        <span aria-hidden="true">i</span>
        <p>This application is a research workspace, not financial advice. It does not place trades.</p>
      </div>
    </main>
  )
}

function MarketDataAdminRoute() {
  const { user } = useAuth()
  return user?.isMarketDataAdmin
    ? <MarketDataPage />
    : <Navigate to="/dashboard" replace />
}

function NewsAdminRoute() {
  const { user } = useAuth()
  return user?.isMarketDataAdmin
    ? <NewsAdminPage />
    : <Navigate to="/dashboard" replace />
}

const newsProviderChoices = ['Moneywise', 'ETnow'] as const

function NewsAdminPage() {
  const [overview, setOverview] = useState<NewsOverview | null>(null)
  const [providers, setProviders] = useState<NewsProvider[]>([])
  const [articles, setArticles] = useState<NewsArticle[]>([])
  const [logs, setLogs] = useState<NewsServiceLog[]>([])
  const [selectedProvider, setSelectedProvider] = useState<string>(newsProviderChoices[0])
  const [sourceUrl, setSourceUrl] = useState('')
  const [integrationType, setIntegrationType] = useState('Website')
  const [pollIntervalSeconds, setPollIntervalSeconds] = useState(300)
  const [isEnabled, setIsEnabled] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [isSaving, setIsSaving] = useState(false)
  const initialized = useRef(false)

  const refresh = useCallback(async () => {
    try {
      const [nextOverview, nextProviders, nextArticles, nextLogs] = await Promise.all([
        getNewsOverview(),
        getNewsProviders(),
        getNewsArticles(),
        getNewsLogs(),
      ])
      setOverview(nextOverview)
      setProviders(nextProviders)
      setArticles(nextArticles)
      setLogs(nextLogs)
      if (!initialized.current) {
        const initial = nextProviders.find(provider => provider.provider === selectedProvider)
        setSourceUrl(initial?.sourceUrl ?? '')
        setIntegrationType(initial?.integrationType ?? 'Website')
        setPollIntervalSeconds(initial?.pollIntervalSeconds ?? 300)
        setIsEnabled(initial?.isEnabled ?? false)
        initialized.current = true
      }
      setError('')
    } catch (caught) {
      setError(caught instanceof ApiError
        ? caught.message
        : 'News service status could not be loaded. Please try again.')
    }
  }, [selectedProvider])

  useEffect(() => {
    const initialRefresh = window.setTimeout(() => void refresh(), 0)
    const timer = window.setInterval(() => void refresh(), 30_000)
    return () => {
      window.clearTimeout(initialRefresh)
      window.clearInterval(timer)
    }
  }, [refresh])

  const selectedConfiguration = providers.find(provider => provider.provider === selectedProvider)

  async function handleSave(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setError('')
    setNotice('')
    setIsSaving(true)
    try {
      await saveNewsProvider(
        selectedProvider,
        sourceUrl.trim(),
        integrationType,
        pollIntervalSeconds,
        isEnabled,
      )
      setNotice(`${selectedProvider} news source saved.`)
      await refresh()
    } catch (caught) {
      setError(caught instanceof ApiError ? caught.message : 'News source could not be saved.')
    } finally {
      setIsSaving(false)
    }
  }

  async function handleProviderAction(action: 'run' | 'stop') {
    setError('')
    setNotice('')
    try {
      if (action === 'run') {
        await runNewsProvider(selectedProvider)
        setNotice('Manual fetch requested. Service status will update when the worker processes it.')
      } else {
        await stopNewsProvider(selectedProvider)
        setNotice('Provider polling stop requested.')
      }
      await refresh()
    } catch (caught) {
      setError(caught instanceof ApiError ? caught.message : 'News provider action could not be completed.')
    }
  }

  return (
    <main className="page-content market-data-page news-page">
      <div className="page-heading">
        <div>
          <p className="eyebrow">ADMINISTRATION</p>
          <h1>News ingestion</h1>
          <p className="muted">Configure news sources, review normalized articles, and monitor worker activity.</p>
        </div>
        <button className="button button-quiet" onClick={() => void refresh()} type="button">Refresh status</button>
      </div>
      {error && <p className="global-error" role="alert">{error}</p>}
      {notice && <p className="market-data-notice" role="status">{notice}</p>}
      <section className="market-metrics" aria-label="News service metrics">
        <MetricCard label="Tables" value={overview?.tableCount} />
        <MetricCard label="Stored rows" value={overview?.totalRows} />
        <MetricCard label="Articles" value={overview?.articleCount} />
        <MetricCard label="Articles · last hour" value={overview?.articlesLastHour} />
        <MetricCard label="Services running" value={overview?.runningProviderCount} />
        <MetricCard label="Enabled services" value={overview?.enabledProviderCount} />
      </section>
      <section className="market-data-panel">
        <div className="market-data-panel-heading">
          <div><p className="eyebrow">PROVIDER SETUP</p><h2>Source configuration</h2></div>
          <label>
            Provider
            <select
              onChange={event => {
                const provider = event.target.value
                const configured = providers.find(item => item.provider === provider)
                setSelectedProvider(provider)
                setSourceUrl(configured?.sourceUrl ?? '')
                setIntegrationType(configured?.integrationType ?? 'Website')
                setPollIntervalSeconds(configured?.pollIntervalSeconds ?? 300)
                setIsEnabled(configured?.isEnabled ?? false)
              }}
              value={selectedProvider}
            >
              {newsProviderChoices.map(provider => <option key={provider} value={provider}>{provider}</option>)}
            </select>
          </label>
        </div>
        <form className="market-data-form" onSubmit={handleSave}>
          <label>
            Provider page/API URL
            <input
              autoComplete="url"
              maxLength={2048}
              onChange={event => setSourceUrl(event.target.value)}
              placeholder={selectedProvider === 'Moneywise'
                ? 'https://www.moneywise.com/…'
                : 'https://www.etnownews.com/…'}
              required
              type="url"
              value={sourceUrl}
            />
          </label>
          <label>
            Integration
            <select onChange={event => setIntegrationType(event.target.value)} value={integrationType}>
              <option value="Website">Website page</option>
              <option value="Api">JSON API</option>
            </select>
          </label>
          <label>
            Poll interval (seconds)
            <input
              max={86400}
              min={60}
              onChange={event => setPollIntervalSeconds(Number(event.target.value))}
              required
              type="number"
              value={pollIntervalSeconds}
            />
          </label>
          <label className="checkbox-field">
            <input checked={isEnabled} onChange={event => setIsEnabled(event.target.checked)} type="checkbox" />
            Enabled
          </label>
          <button className="button button-primary" disabled={isSaving} type="submit">
            {isSaving ? 'Saving…' : 'Save provider'}
          </button>
        </form>
        <div className="provider-runtime">
          <p><strong>Status:</strong> {selectedConfiguration?.status ?? 'Not configured'}</p>
          <p><strong>Last run:</strong> {selectedConfiguration?.lastRunAt
            ? new Date(selectedConfiguration.lastRunAt).toLocaleString()
            : 'No run recorded'}</p>
          <p><strong>Last successful run:</strong> {selectedConfiguration?.lastSuccessfulRunAt
            ? new Date(selectedConfiguration.lastSuccessfulRunAt).toLocaleString()
            : 'No successful run recorded'}</p>
          <p><strong>Last new article:</strong> {selectedConfiguration?.lastArticleAt
            ? new Date(selectedConfiguration.lastArticleAt).toLocaleString()
            : 'No articles fetched'}</p>
          {selectedConfiguration?.lastError
            && <p className="form-error"><strong>Latest error:</strong> {selectedConfiguration.lastError}</p>}
          <div className="market-data-actions">
            <button className="button button-primary" onClick={() => void handleProviderAction('run')} type="button">
              Run now
            </button>
            <button className="button button-quiet" onClick={() => void handleProviderAction('stop')} type="button">
              Stop service
            </button>
          </div>
        </div>
      </section>
      <section className="market-data-panel">
        <div className="market-data-panel-heading">
          <div><p className="eyebrow">NORMALIZED NEWS</p><h2>Recent articles</h2></div>
          <span className="muted">{overview?.analysisCount ?? 0} queued/analyzed</span>
        </div>
        <div className="market-table-wrap">
          <table>
            <thead><tr><th>Published</th><th>Provider</th><th>Headline</th><th>Summary</th></tr></thead>
            <tbody>
              {articles.slice(0, 25).map(article => (
                <tr key={article.id}>
                  <td>{article.publishedAt ? new Date(article.publishedAt).toLocaleString() : '—'}</td>
                  <td>{article.provider}</td>
                  <td><a href={article.url} rel="noreferrer" target="_blank">{article.title}</a></td>
                  <td>{article.summary ?? '—'}</td>
                </tr>
              ))}
              {!articles.length && <tr><td colSpan={4}>No news articles have been fetched.</td></tr>}
            </tbody>
          </table>
        </div>
      </section>
      <section className="market-data-panel">
        <div className="market-data-panel-heading">
          <div><p className="eyebrow">SERVICE ACTIVITY</p><h2>Recent logs</h2></div>
          <span className="muted">{overview?.logCount ?? 0} total log rows</span>
        </div>
        <div className="market-table-wrap">
          <table>
            <thead><tr><th>Time</th><th>Provider</th><th>Level</th><th>Event</th><th>Details</th></tr></thead>
            <tbody>
              {logs.slice(0, 25).map(log => (
                <tr key={log.id}>
                  <td>{new Date(log.occurredAt).toLocaleString()}</td>
                  <td>{log.provider ?? 'System'}</td>
                  <td>{log.level}</td>
                  <td>{log.event}</td>
                  <td>{log.message}</td>
                </tr>
              ))}
              {!logs.length && <tr><td colSpan={5}>No news service events have been recorded.</td></tr>}
            </tbody>
          </table>
        </div>
      </section>
    </main>
  )
}

const providerChoices = [
  { name: 'Binance', transports: ['WebSocket', 'RestPolling'], credentials: [] as string[] },
  { name: 'Zerodha', transports: ['WebSocket'], credentials: ['ApiKey', 'AccessToken'] },
  { name: 'GenericWebhook', transports: ['Webhook'], credentials: ['WebhookToken'] },
] as const

function MarketDataPage() {
  const [overview, setOverview] = useState<MarketDataOverview | null>(null)
  const [providers, setProviders] = useState<MarketDataProvider[]>([])
  const [logs, setLogs] = useState<MarketDataLog[]>([])
  const [selectedProvider, setSelectedProvider] = useState<string>(providerChoices[0].name)
  const [transport, setTransport] = useState<string>(providerChoices[0].transports[0])
  const [credentials, setCredentials] = useState<Record<string, string>>({})
  const [canonicalSymbol, setCanonicalSymbol] = useState('')
  const [providerSymbol, setProviderSymbol] = useState('')
  const [providerInstrumentId, setProviderInstrumentId] = useState('')
  const [isEnabled, setIsEnabled] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [isSaving, setIsSaving] = useState(false)
  const initialized = useRef(false)

  const refresh = useCallback(async () => {
    try {
      const [nextOverview, nextProviders, nextLogs] = await Promise.all([
        getMarketDataOverview(),
        getMarketDataProviders(),
        getMarketDataLogs(),
      ])
      setOverview(nextOverview)
      setProviders(nextProviders)
      setLogs(nextLogs)
      if (!initialized.current) {
        const initialConfiguration = nextProviders.find(provider => provider.provider === selectedProvider)
        setTransport(initialConfiguration?.transport ?? providerChoices[0].transports[0])
        setIsEnabled(initialConfiguration?.isEnabled ?? false)
        initialized.current = true
      }
      setError('')
    } catch (caught) {
      setError(caught instanceof ApiError
        ? caught.message
        : 'Market data status could not be loaded. Please try again.')
    }
  }, [selectedProvider])

  useEffect(() => {
    const initialRefresh = window.setTimeout(() => void refresh(), 0)
    const timer = window.setInterval(() => void refresh(), 30_000)
    return () => {
      window.clearTimeout(initialRefresh)
      window.clearInterval(timer)
    }
  }, [refresh])

  const selectedChoice = providerChoices.find(choice => choice.name === selectedProvider) ?? providerChoices[0]
  const selectedConfiguration = providers.find(provider => provider.provider === selectedProvider)

  async function handleSaveProvider(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setError('')
    setNotice('')
    setIsSaving(true)
    try {
      await saveMarketDataProvider(
        selectedProvider,
        transport,
        isEnabled,
        Object.fromEntries(Object.entries(credentials).filter(([, value]) => value.trim())),
      )
      setCredentials({})
      setNotice(`${selectedProvider} configuration saved. Secret values are not returned by the API.`)
      await refresh()
    } catch (caught) {
      setError(caught instanceof ApiError ? caught.message : 'Provider configuration could not be saved.')
    } finally {
      setIsSaving(false)
    }
  }

  async function handleSaveInstrument(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setError('')
    setNotice('')
    try {
      await saveMarketInstrument({
        provider: selectedProvider,
        canonicalSymbol,
        providerSymbol,
        providerInstrumentId,
        isEnabled: true,
      })
      setCanonicalSymbol('')
      setProviderSymbol('')
      setProviderInstrumentId('')
      setNotice('Instrument mapping saved.')
      await refresh()
    } catch (caught) {
      setError(caught instanceof ApiError ? caught.message : 'Instrument mapping could not be saved.')
    }
  }

  async function handleProviderAction(action: 'run' | 'stop') {
    setError('')
    setNotice('')
    try {
      if (action === 'run') {
        await runMarketDataProvider(selectedProvider)
        setNotice('Provider start requested. Status will update when the service connects.')
      } else {
        await stopMarketDataProvider(selectedProvider)
        setNotice('Provider stop requested.')
      }
      await refresh()
    } catch (caught) {
      setError(caught instanceof ApiError ? caught.message : 'Provider action could not be completed.')
    }
  }

  async function handleInstrumentToggle(instrument: MarketDataProvider['instruments'][number]) {
    setError('')
    setNotice('')
    try {
      await saveMarketInstrument({
        provider: instrument.provider,
        canonicalSymbol: instrument.canonicalSymbol,
        providerSymbol: instrument.providerSymbol,
        providerInstrumentId: instrument.providerInstrumentId,
        isEnabled: !instrument.isEnabled,
      })
      setNotice(`${instrument.canonicalSymbol} mapping ${instrument.isEnabled ? 'disabled' : 'enabled'}.`)
      await refresh()
    } catch (caught) {
      setError(caught instanceof ApiError ? caught.message : 'Instrument mapping could not be updated.')
    }
  }

  return (
    <main className="page-content market-data-page">
      <div className="page-heading">
        <div>
          <p className="eyebrow">ADMINISTRATION</p>
          <h1>Market data ingestion</h1>
          <p className="muted">Configure provider connections, canonical instruments, and service operations.</p>
        </div>
        <button className="button button-quiet" onClick={() => void refresh()} type="button">Refresh status</button>
      </div>
      {error && <p className="global-error" role="alert">{error}</p>}
      {notice && <p className="market-data-notice" role="status">{notice}</p>}
      <section className="market-metrics" aria-label="Market data metrics">
        <MetricCard label="Tables" value={overview?.tableCount} />
        <MetricCard label="Stored rows" value={overview?.totalRows} />
        <MetricCard label="Ticks · last hour" value={overview?.ticksLastHour} />
        <MetricCard label="Candles" value={overview?.candleCount} />
        <MetricCard label="Services running" value={overview?.runningProviderCount} />
        <MetricCard label="Enabled services" value={overview?.enabledProviderCount} />
      </section>
      <section className="market-data-panel">
        <div className="market-data-panel-heading">
          <div>
            <p className="eyebrow">PROVIDER SETUP</p>
            <h2>Connections and instruments</h2>
          </div>
          <label>
            Provider
            <select
              onChange={event => {
                const provider = event.target.value
                const choice = providerChoices.find(item => item.name === provider) ?? providerChoices[0]
                const configured = providers.find(item => item.provider === provider)
                setSelectedProvider(provider)
                setTransport(configured?.transport ?? choice.transports[0])
                setIsEnabled(configured?.isEnabled ?? false)
                setCredentials({})
              }}
              value={selectedProvider}
            >
              {providerChoices.map(choice => <option key={choice.name} value={choice.name}>{choice.name}</option>)}
            </select>
          </label>
        </div>
        <form className="market-data-form" onSubmit={handleSaveProvider}>
          <label>
            Integration
            <select onChange={event => setTransport(event.target.value)} value={transport}>
              {selectedChoice.transports.map(value => <option key={value} value={value}>{value}</option>)}
            </select>
          </label>
          {selectedChoice.credentials.map(credential => (
            <label key={credential}>
              {credential}
              <input
                autoComplete="new-password"
                onChange={event => setCredentials(current => ({ ...current, [credential]: event.target.value }))}
                placeholder={selectedConfiguration?.hasCredentials ? 'Saved securely; leave blank to keep current value' : 'Required to connect'}
                type="password"
                value={credentials[credential] ?? ''}
              />
            </label>
          ))}
          <label className="checkbox-field">
            <input checked={isEnabled} onChange={event => setIsEnabled(event.target.checked)} type="checkbox" />
            Enabled
          </label>
          <button className="button button-primary" disabled={isSaving} type="submit">
            {isSaving ? 'Saving…' : 'Save provider'}
          </button>
        </form>
        <div className="provider-runtime">
          <p><strong>Status:</strong> {selectedConfiguration?.status ?? 'Not configured'}</p>
          <p><strong>Last connection:</strong> {selectedConfiguration?.lastConnectedAt
            ? new Date(selectedConfiguration.lastConnectedAt).toLocaleString()
            : 'No successful connection recorded'}</p>
          <p><strong>Last tick:</strong> {selectedConfiguration?.lastTickAt
            ? new Date(selectedConfiguration.lastTickAt).toLocaleString()
            : 'No ticks received'}</p>
          {selectedConfiguration?.lastError && <p className="form-error"><strong>Latest error:</strong> {selectedConfiguration.lastError}</p>}
          <div className="market-data-actions">
            <button className="button button-primary" onClick={() => void handleProviderAction('run')} type="button">Run / start service</button>
            <button className="button button-quiet" onClick={() => void handleProviderAction('stop')} type="button">Stop service</button>
          </div>
        </div>
        <form className="market-data-form instrument-form" onSubmit={handleSaveInstrument}>
          <h3>Add or update instrument mapping</h3>
          <label>
            Canonical symbol
            <input onChange={event => setCanonicalSymbol(event.target.value)} placeholder="NIFTY50" required value={canonicalSymbol} />
          </label>
          <label>
            Provider symbol
            <input onChange={event => setProviderSymbol(event.target.value)} placeholder="BTCUSDT" required value={providerSymbol} />
          </label>
          <label>
            Provider instrument ID
            <input onChange={event => setProviderInstrumentId(event.target.value)} placeholder="Provider token / symbol" required value={providerInstrumentId} />
          </label>
          <button className="button button-primary" type="submit">Save instrument</button>
        </form>
        <div className="market-table-wrap">
          <h3>Configured instruments</h3>
          <table>
            <thead><tr><th>Canonical</th><th>Provider symbol</th><th>Provider ID</th><th>Status</th><th>Action</th></tr></thead>
            <tbody>
              {(selectedConfiguration?.instruments ?? []).map(instrument => (
                <tr key={instrument.id}>
                  <td>{instrument.canonicalSymbol}</td>
                  <td>{instrument.providerSymbol}</td>
                  <td>{instrument.providerInstrumentId}</td>
                  <td>{instrument.isEnabled ? 'Enabled' : 'Disabled'}</td>
                  <td>
                    <button className="button button-quiet" onClick={() => void handleInstrumentToggle(instrument)} type="button">
                      {instrument.isEnabled ? 'Disable' : 'Enable'}
                    </button>
                  </td>
                </tr>
              ))}
              {!selectedConfiguration?.instruments.length && <tr><td colSpan={5}>No instruments configured.</td></tr>}
            </tbody>
          </table>
        </div>
      </section>
      <section className="market-data-panel">
        <div className="market-data-panel-heading">
          <div><p className="eyebrow">SERVICE ACTIVITY</p><h2>Recent logs</h2></div>
          <span className="muted">{overview?.logCount ?? 0} total log rows</span>
        </div>
        <div className="market-table-wrap">
          <table>
            <thead><tr><th>Time</th><th>Provider</th><th>Level</th><th>Event</th><th>Details</th></tr></thead>
            <tbody>
              {logs.slice(0, 25).map(log => (
                <tr key={log.id}>
                  <td>{new Date(log.occurredAt).toLocaleString()}</td>
                  <td>{log.provider ?? 'System'}</td>
                  <td>{log.level}</td>
                  <td>{log.event}</td>
                  <td>{log.message}</td>
                </tr>
              ))}
              {!logs.length && <tr><td colSpan={5}>No service events have been recorded.</td></tr>}
            </tbody>
          </table>
        </div>
      </section>
    </main>
  )
}

function MetricCard({ label, value }: { label: string; value: number | undefined }) {
  return (
    <article className="metric-card">
      <p className="eyebrow">{label}</p>
      <strong>{value?.toLocaleString() ?? '—'}</strong>
    </article>
  )
}

function ProfilePage() {
  const { user } = useAuth()
  const [profile, setProfile] = useState<UserProfile | null>(null)
  const [error, setError] = useState('')

  useEffect(() => {
    let active = true
    getProfile()
      .then((result) => {
        if (active) setProfile(result)
      })
      .catch(() => {
        if (active) setError('We could not load your profile. Please refresh the page.')
      })
    return () => {
      active = false
    }
  }, [])

  return (
    <main className="page-content profile-page">
      <p className="eyebrow">ACCOUNT</p>
      <h1>Your profile</h1>
      <p className="muted">The details associated with your workspace.</p>
      <section className="profile-card" aria-label="Profile details">
        {error ? <p className="form-error" role="alert">{error}</p> : (
          <>
            <div className="profile-avatar" aria-hidden="true">{(profile?.displayName || user?.email || 'U').charAt(0).toUpperCase()}</div>
            <dl>
              <div><dt>Name</dt><dd>{profile?.displayName || 'Not provided'}</dd></div>
              <div><dt>Email</dt><dd>{profile?.email || user?.email || 'Loading…'}</dd></div>
              <div><dt>Account ID</dt><dd className="account-id">{profile?.id || 'Loading…'}</dd></div>
            </dl>
          </>
        )}
      </section>
    </main>
  )
}

function NotFoundPage() {
  return <main className="loading-state"><h1>Page not found</h1><Link to="/dashboard">Return to dashboard</Link></main>
}

export default App
