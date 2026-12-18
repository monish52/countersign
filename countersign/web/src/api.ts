import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr'
import { QueryClient, useMutation, useQuery } from '@tanstack/react-query'
import { useEffect, useState } from 'react'

export type Person = { id: string; name: string; role: 'analyst' | 'quality' | 'admin'; title: string }
/** What anyone may know before signing in. */
export type Lab = { practice: boolean; fresh: boolean; timeZone: string; people: Person[] }
export type Field = {
  key: string
  label: string
  kind: 'number' | 'count' | 'time' | 'code' | 'person' | 'text'
  unit?: string
  decimals: number
  step?: string
  required: boolean
}
export type Step = { key: string; label: string; eventType: string; unit?: string; help: string; typical: number; machine?: string }
export type Method = {
  id: string
  name: string
  plain: string
  resultField: string
  limit: string
  low?: number
  high?: number
  resultUnit: string
  formula?: string
  onPaper: boolean
  warming?: { from: string; until: string; minHours: number; low: number; high: number }
  steps: Step[]
  fields: Field[]
}
export type Setup = { claude: boolean; boxUrl: string; reasons?: string[]; methods: Method[] }
export type Status = 'waiting' | 'testing' | 'confirm' | 'review' | 'ready' | 'approved' | 'rejected'
export type SampleLine = {
  id: string
  product: string
  batch: string
  methodId: string
  status: Status
  createdAt: number
  decidedAt?: number
  decidedBy?: string
  analyst: string
  openCount: number
  confirmedCount: number
  eventCount: number
  onPaper: boolean
  finishedBy?: string
  finishedAt?: number
}
export type Box = { x: number; y: number; w: number; h: number }
export type Entry = {
  key: string
  readValue?: string
  value?: string
  confidence: number
  confirmedBy?: string
  box?: Box
  needsPerson: boolean
}
/** One signed record. Every box counts from 1, so a record is named by its box and its number together. */
export type BoxEvent = {
  boxId: string
  seq: number
  type: string
  at: number
  sampleId?: string
  step?: string
  value?: number
  unit?: string
  photoSha?: string
  machine?: string
  spots?: Box[]
  hash: string
  prevHash: string
  signature: string
}
export type Finding = {
  id: number
  sampleId: string
  rule: string
  severity: 'critical' | 'major' | 'minor'
  needs: 'paper' | 'both' | 'device'
  title: string
  detail: string
  field?: string
  step?: string
  paper?: string
  device?: string
  seqs?: string
  status: 'open' | 'confirmed' | 'cleared'
  raisedAt: number
  decidedBy?: string
  decidedAt?: number
  reason?: string
}
export type FindingLine = Finding & { product: string; batch: string; methodId: string; analyst: string }
export type AuditLine = {
  seq: number
  at: number
  actor: string
  action: string
  subject: string
  detail: string
  prevHash: string
  hash: string
}
export type Sheet = { id: number; reader: string; readMs: number; uploadedBy: string; uploadedAt: number; sha: string }
export type NotUsed = { boxId: string; seq: number; reason: string; setBy: string; setAt: number }
export type TypedIn = { step: string; value: number; typedBy: string; typedAt: number }
export type Direct = {
  result?: number
  passes: boolean
  used: string[]
  late: string[]
  missing: string[]
  notUsed: NotUsed[]
  typed: TypedIn[]
}
export type SampleFull = {
  sample: SampleLine & { decisionNote?: string; analystId: string }
  analyst: string
  method: Method
  /** For a test without paper: how its readings stand right now. */
  direct?: Direct
  sheet?: Sheet
  earlierSheets: { id: number; uploadedBy: string; uploadedAt: number }[]
  entries: Entry[]
  events: BoxEvent[]
  findings: Finding[]
  history: AuditLine[]
  stickers: { field: string; boxId?: string; seq?: number; print?: number }[]
}
/** What is printed on a sticker. The server reads only the code. */
export type StickerFace = { code: string; reading: string; when: string; sample: string; no: number; print: number; signedBy?: string }
export type BenchBox = {
  id: string
  name: string
  place: string
  status: 'active' | 'off' | 'invited'
  lastSeq: number
  lastSeen?: number
  enrolCode?: string
  fingerprint?: string
  recent: BoxEvent[]
  machines: MachineLine[]
}
export type RuleLine = { rule: string; title: string; needs: string; confirmed: number; cleared: number; open: number }
export type Period = {
  days: number
  sheets: number
  provable: number
  agree: number
  problems: number
  confirmed: number
  cleared: number
  open: number
  readings: ReadingCounts
  rules: RuleLine[]
  boxes: { id: string; name: string; records: number }[]
}
export type ReadingCounts = {
  fromMachine: number
  fromPhoto: number
  typed: number
  explained: number
  unexplained: number
  tests: number
  total: number
}
export type MachineLine = {
  id: string
  boxId: string
  name: string
  wayIn: 'port' | 'file' | 'camera'
  what: string
  lastAt: number
  lastValue?: number
  lastUnit?: string
  quiet: boolean
}
export type OverduePlate = { id: string; product: string; labelledAt: number; collected: boolean }
/** A reading that belongs to no test. The name is what the machine was told it was testing. */
export type StrayReading = { boxId: string; seq: number; at: number; name?: string; machine: string; value?: number; unit?: string }
export type Overview = {
  counts: Partial<Record<Status, number>>
  period: Period
  readings: ReadingCounts
  /** Problems waiting for a decision, for the number beside the menu. */
  open: number
  overdue: OverduePlate[]
  strays: StrayReading[]
  strayCount: number
  quiet: MachineLine[]
  activity: AuditLine[]
}
export type BoxLive = {
  boxId: string
  joined: boolean
  online: boolean
  connected: boolean
  waiting: number
  lastSeq: number
  problem?: string
  printer?: boolean
  /** Which page has the bench: a word that page picked for itself. Empty when the box has just started. */
  bench?: string
  scale: { value: number; stable: boolean; unit: string; text: string; real: boolean; clearFirst?: boolean }
  machines: MachineView[]
}
/** One machine plugged into the box, and the last thing it said. */
export type MachineView = {
  id: string
  name: string
  wayIn: 'port' | 'file' | 'camera'
  lastAt?: number
  lastText?: string
  problem?: string
}

const store = {
  get: () => sessionStorage.getItem('token') ?? '',
  set: (t: string) => sessionStorage.setItem('token', t),
  clear: () => sessionStorage.removeItem('token'),
}
export const signedIn = () => store.get() !== ''

/** No answer at all, or a 502 to 504 from the host in front of the server. A free host needs about 15 seconds to wake up, so it is worth asking again. */
const asleep = (e: Error) => e instanceof Refused && (e.status === 0 || e.status >= 502)

export const queries = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 5_000,
      gcTime: 60 * 60_000, // a page seen once comes back at once
      networkMode: 'always',
      refetchOnWindowFocus: false,
      retry: (tries, e) => tries < (asleep(e) ? 15 : 0),
      retryDelay: 2_000,
    },
  },
})

// Pictures are held in memory under a blob: address. When the cache drops one, the address has to be given back too.
queries.getQueryCache().subscribe((e) => {
  if (e.type === 'removed' && e.query.queryKey[0] === 'picture' && typeof e.query.state.data === 'string')
    URL.revokeObjectURL(e.query.state.data)
})

/** The server said no, and the message is fit to show. */
export class Refused extends Error {
  readonly status: number
  constructor(message: string, status = 0) {
    super(message)
    this.status = status
  }
}

/** While the practice lab is made again nobody is signed in, and that is no reason to leave the page. */
let settingUp = false

async function call(path: string, init: RequestInit = {}) {
  const headers = {
    ...(init.body && !(init.body instanceof FormData) ? { 'content-type': 'application/json' } : {}),
    authorization: `Bearer ${store.get()}`,
  }
  const r = await fetch(path, { ...init, headers }).catch(() => {
    throw new Refused("The server isn't answering. It may be waking up, which takes about 15 seconds. Then try again.")
  })
  if (r.status === 401 && path !== '/api/sign-in' && !settingUp) {
    store.clear()
    location.reload() // asks who is working, then comes back to this page
  }
  if (!r.ok) throw new Refused((await r.json().catch(() => null))?.message ?? 'Something went wrong on the server. Try again.', r.status)
  return r
}
const body = (v: unknown) => JSON.stringify(v)
export const get = async <T>(path: string): Promise<T> => {
  const answer = await (await call(`/api${path}`)).json().catch(() => {
    throw new Refused('The server is still waking up. Try again in a few seconds.', 503) // the host sent a page of its own
  })
  if (path === '/people') zone = (answer as Lab).timeZone
  return answer
}
export const send = async <T>(method: 'POST' | 'PUT' | 'DELETE', path: string, v?: unknown): Promise<T> => {
  const text = await (await call(`/api${path}`, { method, body: v instanceof FormData ? v : v === undefined ? undefined : body(v) })).text()
  return (text ? JSON.parse(text) : undefined) as T
}
export const getBlob = async (path: string, v?: unknown) =>
  (await call(`/api${path}`, v === undefined ? {} : { method: 'POST', body: body(v) })).blob()

export async function signIn(userId: string, pin: string) {
  const { token } = await send<{ token: string }>('POST', '/sign-in', { userId, pin })
  store.set(token)
  // Pages on screen ask again as the new person; everything else is forgotten.
  queries.removeQueries({ type: 'inactive' })
  await queries.invalidateQueries()
}
/** Makes the practice lab again and signs in as the quality officer, who is there from the start. */
export async function startAgain() {
  settingUp = true
  try {
    await send('POST', '/practice/reset')
    await signIn('farah', '1234')
  } finally {
    settingUp = false
  }
}
export function signOut() {
  // The server ends the session by itself. Nobody has to wait for that, and this browser forgets it either way.
  void call('/api/sign-out', { method: 'POST', keepalive: true }).catch(() => {})
  store.clear()
  queries.clear()
  location.assign('/sign-in')
}

export const useGet = <T>(path: string | null) => useQuery({ queryKey: [path], queryFn: () => get<T>(path!), enabled: path !== null })
/** Who can sign in, and the lab's time zone. Times on paper come from the lab's wall clock, so the screens use it too. */
export const usePeople = () => useGet<Lab>('/people').data
export const useMe = () => useGet<Person>('/me').data
export const useSetup = () => useGet<Setup>('/setup').data
export const useSend = <T = void, V = unknown>(method: 'POST' | 'PUT', path: string | ((v: V) => string)) =>
  useMutation<T, Error, V>({ mutationFn: (v) => send<T>(method, typeof path === 'string' ? path : path(v), v) })

/** Pictures need the sign-in too, so they are fetched and held in memory instead of linked. */
export const usePicture = (path: string | null | undefined) =>
  useQuery({
    queryKey: ['picture', path],
    queryFn: async () => URL.createObjectURL(await getBlob(path!)),
    enabled: !!path,
    staleTime: Infinity,
    gcTime: 10 * 60_000,
  }).data

/** The server says only that something changed. Every open query then asks again. Answers whether the line to the server is down. */
export function useLive() {
  const [down, setDown] = useState(false)
  useEffect(() => {
    const hub = new HubConnectionBuilder()
      .withUrl('/live', { accessTokenFactory: store.get })
      .withAutomaticReconnect({ nextRetryDelayInMilliseconds: () => 3000 }) // never gives up: a sleeping server comes back
      .configureLogging(LogLevel.Error)
      .build()
    let timer = 0
    const refresh = () => {
      clearTimeout(timer)
      timer = window.setTimeout(
        () => queries.invalidateQueries({ predicate: (q) => q.queryKey[0] !== 'picture' && q.queryKey[0] !== '/setup' }),
        60,
      )
    }
    hub.on('changed', refresh)
    hub.onreconnecting(() => setDown(true))
    hub.onreconnected(() => {
      setDown(false)
      refresh()
    })
    // Automatic reconnect only covers a lost connection, so the first one gets its own retry.
    let gone = false,
      retry = 0
    const begin = (): Promise<void> =>
      hub.start().then(
        () => {
          setDown(false)
          refresh()
        },
        () => {
          if (gone) return
          setDown(true)
          retry = window.setTimeout(begin, 3000)
        },
      )
    const started = begin()
    return () => {
      gone = true
      clearTimeout(timer)
      clearTimeout(retry)
      started.then(() => hub.stop())
    }
  }, [])
  return down
}

/** The bench box talks to this page directly, the way a box on the same desk would. */
export function useBox(url?: string) {
  const [live, setLive] = useState<BoxLive | null>(null)
  const [lost, setLost] = useState(false)
  // A word this page picks for itself. The box uses it to say whose turn it is, and to notice when the page is gone.
  const [by] = useState(() => Math.random().toString(36).slice(2, 12))
  useEffect(() => {
    if (url === undefined) return
    let source: EventSource,
      retry = 0
    const open = () => {
      source = new EventSource(`${url}/box/live?by=${by}`)
      source.onmessage = (m) => {
        setLive(JSON.parse(m.data))
        setLost(false)
      }
      source.onerror = () => {
        setLost(true)
        // The browser tries again after a dropped line, but not after an error page from a host that is waking up.
        if (source.readyState === EventSource.CLOSED) retry = window.setTimeout(open, 3000)
      }
    }
    open()
    return () => {
      clearTimeout(retry)
      source.close()
    }
  }, [url, by])
  const raw = async <T>(path: string, v: unknown = {}): Promise<T> => {
    // A box on the desk never sees the sign-in. A box beside the server is reached through it, and the server asks who it is.
    const who: Record<string, string> = url ? {} : { authorization: `Bearer ${store.get()}` }
    const r = await fetch(`${url}/box/${path}`, {
      method: 'POST',
      headers: { 'content-type': 'application/json', ...who },
      body: body(v),
    }).catch(() => {
      throw new Refused('The bench box is not answering. Try again in a moment.')
    })
    if (!r.ok) throw new Refused((await r.json().catch(() => null))?.message ?? 'The box refused that.')
    const text = await r.text()
    return (text ? JSON.parse(text) : []) as T
  }
  const ask = async (path: string, v: unknown = {}) => {
    // A saved weight comes back with the sticker it printed, so the answer is always a list of records.
    const got = await raw<BoxEvent | BoxEvent[]>(path, v)
    return Array.isArray(got) ? got : got.seq ? [got] : []
  }
  return { live: lost ? null : live, lost, ask, raw, by }
}

/** The name a finding uses for a record: "BOX-01:12". */
export const refOf = (e: BoxEvent) => `${e.boxId}:${e.seq}`
export const refsIn = (f?: { seqs?: string }) => new Set((f?.seqs ?? '').split(',').filter(Boolean))

/** A printed sticker: the reading it shows, which print it was, and the words and code on it. */
export type Sticker = { id: string; reading: BoxEvent; step: string; face: StickerFace }
export function stickersIn(events: BoxEvent[], method: Method): Sticker[] {
  return events
    .filter((e) => e.type === 'label')
    .flatMap((l) => {
      const reading = events.find((e) => e.boxId === l.boxId && e.seq === l.value)
      if (!reading?.step) return []
      const print = Number(l.unit?.replace(/\D/g, '')) || 1
      const dp = method.fields.find((f) => f.step === reading.step && f.kind === 'number')?.decimals ?? 2
      return [
        {
          id: `${reading.seq}-${print}`,
          reading,
          step: reading.step,
          face: {
            code: `CS1:${reading.boxId}:${reading.seq}:${reading.hash.slice(0, 12).toUpperCase()}:${print}`,
            reading: `${num(reading.value, dp)} ${reading.unit}`,
            when: `${inLab(reading.at, { day: 'numeric', month: 'short', year: 'numeric' })}, ${clockSec(reading.at)}`,
            sample: reading.sampleId ?? '',
            no: reading.seq,
            print,
          },
        },
      ]
    })
}

/** The lab's time zone, known once /people has answered. Until then it is the browser's own. */
let zone: string | undefined
const inLab = (ms: number, how: Intl.DateTimeFormatOptions) => new Date(ms).toLocaleString('en-GB', { timeZone: zone, ...how })
export const clock = (ms: number) => inLab(ms, { hour: '2-digit', minute: '2-digit' })
export const clockSec = (ms: number) => inLab(ms, { hour: '2-digit', minute: '2-digit', second: '2-digit' })
export const day = (ms: number) => inLab(ms, { day: 'numeric', month: 'short' })
export const shortDate = (ms: number) => inLab(ms, { day: '2-digit', month: '2-digit', year: '2-digit' })
/** The same text for any two moments on one day in the lab. */
export const dayKey = (ms: number) => inLab(ms, { day: '2-digit', month: '2-digit', year: 'numeric' })
export const when = (ms: number) => (dayKey(ms) === dayKey(Date.now()) ? `Today ${clock(ms)}` : `${day(ms)} ${clock(ms)}`)
/** The same inside a sentence: "today at 14:05" or "on 3 Dec at 14:05". */
export const onDay = (ms: number) => (dayKey(ms) === dayKey(Date.now()) ? `today at ${clock(ms)}` : `on ${day(ms)} at ${clock(ms)}`)
export const num = (v: number | undefined, dp: number) => (v === undefined || v === null ? '' : v.toFixed(dp))
export const statusOrder: Status[] = ['review', 'confirm', 'ready', 'testing', 'waiting', 'approved', 'rejected']
