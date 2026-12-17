import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr'
import { QueryClient } from '@tanstack/react-query'
import { createContext, useContext, useEffect, useState } from 'react'

export type Tube = {
  id: number
  name: string
  orderId: string
  at: string
  phase: 'ready' | 'waiting' | 'running' | 'moving' | 'held'
  since: number
  finishAt: number
  urgent: boolean
  step: number
  steps: number
  recipe: string
}
export type Station = { id: string; name: string; kind: string; slots: number; down: boolean }
export type Arm = { tube?: number; from: string; to: string; start: number; end: number; at: string; slipped: boolean }
export type Order = {
  id: string
  name: string
  recipeId: string
  batch: string
  urgent: boolean
  due: number
  arrives: number
  total: number
  done: number
  over: boolean
  held: boolean
  ready?: number
}
export type Block = { station: string; tube: number; from: number; to: number }
export type Ask = { id: number; kind: 'repair' | 'dropped' | 'failed'; title: string; detail: string; choices: string[]; at: number }
export type Decision = { id: number; at: number; text: string; why: string; tried: number; options: { text: string; extra: number }[] }
export type Note = { id: number; at: number; kind: string; text: string }
export type Lab = {
  t: number
  dayStart: number
  running: boolean
  idle: boolean
  speed: number
  mode: 'ahead' | 'urgent' | 'queue'
  notSaving: boolean
  stations: Station[]
  tubes: Tube[]
  arm: Arm
  finished: number
  onTime: number
  moves: number
  records: number
  orders: Order[]
  past: Block[]
  plan: Block[]
  names: Record<string, { name: string; urgent: boolean; recipe: string }>
  asks: Ask[]
  decisions: Decision[]
  notes: Note[]
  heard: number // when this page received it, so movement can be smooth between messages
}
export type RecipeStep = { kind: string; minutes: number }
export type Recipe = { id: string; name: string; steps: RecipeStep[] }
export type LabRecord = {
  seq: number
  type: string
  at: number
  sampleId: string
  step: string
  value?: number
  unit?: string
  hash: string
}
export type DayResult = {
  averageHours: number
  urgentOnTime: number
  doneBySix: number
  doneByNine: number
  writtenByHand: number
  mistakes: number
}
export type Assume = { tubes: number; people: number; writeMinutes: number; slipPercent: number; breakdown: boolean }
export type CompareState = {
  busy: boolean
  percent: number
  problem?: string
  result?: { days: number; assume: Assume; labs: { id: string; name: string; result: DayResult }[] }
}

export const queries = new QueryClient({ defaultOptions: { queries: { staleTime: 2000, retry: 1, refetchOnWindowFocus: false } } })

export async function call<T = void>(path: string, body?: unknown): Promise<T> {
  const r = await fetch(
    `/api${path}`,
    body === undefined ? {} : { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify(body) },
  ).catch(() => {
    throw new Error("The server can't be reached. Check that it is running.")
  })
  const text = await r.text()
  if (!r.ok) {
    let message = 'Something went wrong on the server. Try again.'
    try {
      message = JSON.parse(text).message ?? message
    } catch {
      /* not our own error page, so there is nothing to show from it */
    }
    throw new Error(message)
  }
  return (text ? JSON.parse(text) : undefined) as T
}

export const LabContext = createContext<Lab | null>(null)
export const useLab = () => useContext(LabContext)!

export function useLiveLab() {
  const [lab, setLab] = useState<Lab | null>(null),
    [lost, setLost] = useState(false)
  useEffect(() => {
    const hub = new HubConnectionBuilder()
      .withUrl('/live')
      .withAutomaticReconnect([0, 500, 1500, 3000, 3000, 3000, 5000, 5000, 5000])
      .configureLogging(LogLevel.None)
      .build()
    let warn = 0 // a gap of a second is normal, so only a longer one gets a warning
    const losing = () => {
      warn ||= window.setTimeout(() => setLost(true), 1500)
    }
    const back = () => {
      clearTimeout(warn)
      warn = 0
      setLost(false)
    }
    hub.on('lab', (l: Lab) => {
      setLab({ ...l, heard: performance.now() })
      back()
    })
    hub.onreconnecting(losing)
    hub.onreconnected(back)
    let gone = false,
      retry = 0
    const begin = (): Promise<void> =>
      hub.start().catch(() => {
        if (!gone) {
          losing()
          retry = window.setTimeout(begin, 2000)
        }
      })
    hub.onclose(() => {
      if (!gone) retry = window.setTimeout(begin, 2000)
    })
    const started = begin()
    return () => {
      gone = true
      clearTimeout(retry)
      clearTimeout(warn)
      started.then(() => hub.stop())
    }
  }, [])
  return { lab, lost }
}

/** Fills in the moments between two messages. It stops after a second and a half, so the clock doesn't run on when the server has died. */
export const labTime = (l: Lab) =>
  l.running && !l.idle ? l.t + (Math.min(1500, performance.now() - l.heard) / 1000) * (l.speed / 60) : l.t

export const clock = (t: number) => {
  const m = Math.round(540 + t),
    d = Math.floor(m / 1440)
  return `${String(Math.floor((m % 1440) / 60)).padStart(2, '0')}:${String(m % 60).padStart(2, '0')}${d > 0 ? ` +${d}d` : ''}`
}
export const span = (m: number) => {
  const r = Math.round(Math.abs(m))
  return r < 60 ? `${r} min` : `${Math.floor(r / 60)} h ${r % 60} min`
}

// One colour per test, checked to stay apart for colour-blind eyes. Labels always repeat what the colour says.
const colors: Record<string, string> = { strength: '#2a5bd7', water: '#e08a1e', dissolve: '#c23b7a' }
export const colorOf = (recipe: string) => colors[recipe] ?? '#1d9e8f'
export const kinds: Record<string, string> = { scale: 'Weigh', prep: 'Prepare', warm: 'Keep warm', tester: 'Test' }
