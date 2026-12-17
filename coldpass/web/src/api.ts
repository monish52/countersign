import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr'
import { QueryClient } from '@tanstack/react-query'
import { createContext, useContext, useEffect, useState } from 'react'

export type Kind = 'red' | 'platelets'
export type Cold = {
  id: string
  name: string
  kind: Kind
  temp: number
  top: number
  fault?: 'open' | 'broken'
  sensorOff: boolean
  hot: number
}
export type Site = {
  id: string
  name: string
  owner: string
  x: number
  y: number
  red: number
  platelets: number
  old: number
  held: number
  waiting: number
  colds: Cold[]
}
export type Trip = {
  id: number
  box: Cold
  from: string
  to: string
  kind: Kind
  why: 'supply' | 'rescue' | 'shortage' | 'urgent' | 'return'
  leaves: number
  arrives: number
  bags: number
  gap: number
  trail: [number, number][]
}
export type PlanItem = { bag: number; code: string; group: string; daysLeft: number; here: number; there: number }
export type Plan = {
  id: number
  from: string
  to: string
  kind: Kind
  why: 'rescue' | 'shortage' | 'urgent'
  reason?: string
  minutes: number
  madeAt: number
  saves: number
  items: PlanItem[]
}
export type Alarm = { id: number; cold: string; text: string; since: number; level: number }
export type Bag = {
  id: number
  code: string
  kind: Kind
  group: string
  site: string
  place: string
  state: 'stored' | 'travelling' | 'ward' | 'used' | 'expired' | 'discarded'
  left: number
  life: number
  born: number
  expires: number
  testing: boolean
  held?: string
  crossed: boolean
  chance?: number
}
export type Emergency = {
  id: number
  site: string
  group: string
  units: number
  here: number
  at: number
  done?: number
  missed: number
  missing: number
  coming: number
}
export type Note = { id: number; at: number; kind: 'good' | 'bad' | 'ask'; text: string }
export type Tally = {
  redExpired: number
  plateletsExpired: number
  refused: number
  spoiled: number
  unmet: number
  rescued: number
  trips: number
  backInUse: number
  lost: number
}
export type Network = {
  t: number
  dayZero: number
  running: boolean
  speed: number
  pace: number
  openedAt: number
  records: number
  notSaving: boolean
  sites: Site[]
  trips: Trip[]
  plans: Plan[]
  alarms: Alarm[]
  held: Bag[]
  wards: number
  needs: number
  emergency?: Emergency
  tally: Tally
  notes: Note[]
  heard: number
}
export type Reading = { seq: number; at: number; value: number; signed: boolean }
export type Leg = {
  place: string
  name: string
  sort: 'fridge' | 'box' | 'ward'
  from: number
  to?: number
  top: number
  warmest?: number
  tooWarm: number
  missing: number
  signed: boolean
  readings: Reading[]
}
export type BagFull = {
  bag: Bag
  end?: number
  endWhy?: string
  heldSince: number
  now: number
  passport: { proven: boolean; problems: string[]; accepted: string[]; releasedAt?: number; legs: Leg[] }
}
export type Averages = {
  redMade: number
  plateletsMade: number
  redExpired: number
  plateletsExpired: number
  refused: number
  spoiled: number
  warmUnnoticed: number
  asked: number
  unmet: number
  trips: number
  backInUse: number
  lost: number
  wasted: number
}
export type Guess = { returnPercent: number; faultsAYear: number; phonePercent: number }
export type Range = { low: number; high: number }
export type CompareState = {
  busy: boolean
  percent: number
  problem?: string
  result?: {
    runs: number
    days: number
    guess: Guess
    methods: { id: string; name: string; result: Averages; lostRange: Range; unmetRange: Range }[]
    redPrice: number
    plateletPrice: number
    tripCost: number
  }
}

export const groups = ['O+', 'B+', 'A+', 'AB+', 'O-', 'B-', 'A-', 'AB-']
export const queries = new QueryClient({ defaultOptions: { queries: { staleTime: 1000, retry: 1, refetchOnWindowFocus: false } } })

/** The server said no, and the message is fit to show. */
export class Refused extends Error {
  readonly status: number
  constructor(message: string, status = 0) {
    super(message)
    this.status = status
  }
}

export async function call<T = void>(path: string, body?: unknown): Promise<T> {
  const r = await fetch(
    `/api${path}`,
    body === undefined ? {} : { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify(body) },
  ).catch(() => {
    throw new Refused("The server can't be reached. Check that it is running.")
  })
  const text = await r.text()
  if (!r.ok) {
    let message = 'Something went wrong on the server. Try again.'
    try {
      message = JSON.parse(text).message ?? message
    } catch {
      /* not our own error page, so there is nothing to show from it */
    }
    throw new Refused(message, r.status)
  }
  return (text ? JSON.parse(text) : undefined) as T
}

export const NetworkContext = createContext<Network | null>(null)
export const useNetwork = () => useContext(NetworkContext)!

export function useLiveNetwork() {
  const [network, setNetwork] = useState<Network | null>(null),
    [lost, setLost] = useState(false)
  useEffect(() => {
    const hub = new HubConnectionBuilder()
      .withUrl('/live')
      .withAutomaticReconnect([0, 500, 1500, 3000, 3000, 5000, 5000])
      .configureLogging(LogLevel.None)
      .build()
    let gone = false,
      retry = 0,
      quiet = 0
    // A short break mends itself, so it isn't worth a warning that comes and goes.
    const lose = () => (quiet ||= window.setTimeout(() => setLost(true), 1500))
    hub.on('network', (n: Network) => {
      clearTimeout(quiet)
      quiet = 0
      setNetwork({ ...n, heard: performance.now() })
      setLost(false)
    })
    hub.onreconnecting(lose)
    const begin = (): Promise<void> =>
      hub.start().catch(() => {
        if (!gone) {
          lose()
          retry = window.setTimeout(begin, 2000)
        }
      })
    hub.onclose(() => {
      if (!gone) {
        lose()
        retry = window.setTimeout(begin, 2000)
      }
    })
    const started = begin()
    return () => {
      gone = true
      clearTimeout(retry)
      clearTimeout(quiet)
      started.then(() => hub.stop())
    }
  }, [])
  return { network, lost }
}

/** Network time right now, worked out between messages so boxes glide instead of jumping. It stops after a second and a half, in case the server has died. */
export const timeNow = (n: Network) => n.t + (Math.min(1500, performance.now() - n.heard) / 1000) * n.pace

const real = (n: { dayZero: number }, t: number) => new Date(n.dayZero + t * 60_000)
export const clock = (n: { dayZero: number }, t: number) => real(n, t).toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })
export const date = (n: { dayZero: number }, t: number) =>
  real(n, t).toLocaleDateString('en-GB', { weekday: 'short', day: 'numeric', month: 'short' })
export const span = (m: number) => {
  const r = Math.max(0, Math.round(m))
  return r < 60 ? `${r} min` : r < 1440 ? `${Math.floor(r / 60)} h ${r % 60} min` : `${(r / 1440).toFixed(1)} days`
}
export const daysText = (d: number) =>
  d <= 0 ? 'expired' : d < 1 ? `${Math.max(1, Math.round(d * 24))} hours` : `${d < 10 ? d.toFixed(1) : Math.round(d)} days`
export const siteName = (n: Network, id: string) => n.sites.find((s) => s.id === id)?.name ?? id
export const percent = (x: number) => (x > 0.99 ? '99%+' : x < 0.01 ? '<1%' : `${Math.round(x * 100)}%`)
export const bags = (n: number) => `${n} ${n === 1 ? 'bag' : 'bags'}`
export const rupees = (v: number) =>
  Math.abs(v) >= 100_000 ? `₹${(v / 100_000).toFixed(1)} lakh` : `₹${Math.round(v).toLocaleString('en-IN')}`
