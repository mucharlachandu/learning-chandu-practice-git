/** Problem Details (RFC 9457) returned by the API. */
export interface Problem {
  status: number
  title?: string
  detail?: string
  code?: string
  traceId?: string
  errors?: Record<string, string[]>
}

export class ApiError extends Error {
  readonly problem: Problem
  constructor(problem: Problem) {
    super(problem.detail || problem.title || `Request failed (${problem.status})`)
    this.problem = problem
  }
  get status() { return this.problem.status }
  get code() { return this.problem.code }
}

const UNSAFE = new Set(['POST', 'PUT', 'PATCH', 'DELETE'])
let csrfToken: string | null = null

/** Antiforgery tokens are bound to the signed-in identity, so refresh after login/logout. */
export async function refreshCsrf(): Promise<void> {
  const res = await fetch('/api/auth/csrf', { credentials: 'same-origin' })
  csrfToken = res.ok ? ((await res.json()) as { token: string }).token : null
}

export function newIdempotencyKey(): string {
  return crypto.randomUUID()
}

interface RequestOptions {
  body?: unknown
  idempotencyKey?: string
  signal?: AbortSignal
}

async function request<T>(method: string, url: string, options: RequestOptions = {}, retried = false): Promise<T> {
  if (UNSAFE.has(method) && !csrfToken) await refreshCsrf()
  const headers: Record<string, string> = { Accept: 'application/json' }
  if (options.body !== undefined) headers['Content-Type'] = 'application/json'
  if (UNSAFE.has(method) && csrfToken) headers['X-XSRF-TOKEN'] = csrfToken
  if (options.idempotencyKey) headers['Idempotency-Key'] = options.idempotencyKey

  const res = await fetch(url, {
    method,
    headers,
    credentials: 'same-origin',
    body: options.body === undefined ? undefined : JSON.stringify(options.body),
    signal: options.signal,
  })

  if (res.status === 204) return undefined as T
  const text = await res.text()
  const data = text ? JSON.parse(text) : undefined
  if (res.ok) return data as T

  const problem: Problem = { status: res.status, ...(data ?? {}) }
  // A stale antiforgery token (e.g. after the session changed) is refreshed once, transparently.
  if (problem.code === 'csrf_invalid' && !retried) {
    await refreshCsrf()
    return request<T>(method, url, options, true)
  }
  if (res.status === 429) problem.detail = 'Too many requests. Please wait a moment and try again.'
  throw new ApiError(problem)
}

export const api = {
  get: <T>(url: string, signal?: AbortSignal) => request<T>('GET', url, { signal }),
  post: <T>(url: string, body?: unknown, idempotencyKey?: string) => request<T>('POST', url, { body: body ?? {}, idempotencyKey }),
  put: <T>(url: string, body: unknown) => request<T>('PUT', url, { body }),
}

export function query(params: Record<string, string | number | boolean | undefined | null>): string {
  const q = new URLSearchParams()
  for (const [k, v] of Object.entries(params)) if (v !== undefined && v !== null && v !== '') q.set(k, String(v))
  const s = q.toString()
  return s ? `?${s}` : ''
}
