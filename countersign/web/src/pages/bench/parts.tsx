import type { ReactNode } from 'react'
import type { BoxEvent, BoxLive, Step } from '../../api'

/** Asks the bench box to do something. Gives back the record it signed, or null when it refused. */
export type Act = (path: string, v?: unknown) => Promise<BoxEvent | null>

/** The same question, for an answer that isn't a signed record. */
export type Raw = <T>(path: string, v?: unknown) => Promise<T>

/** What every station of a test without paper is given. */
/** @property by The word this page uses to say the bench is its own. */
export type StationProps = { id: string; step: Step; live: BoxLive | null; act: Act; raw: Raw; by: string }

export const Station = ({
  title,
  help,
  children,
  controls,
}: {
  title: string
  help: ReactNode
  children: ReactNode
  controls: ReactNode
}) => (
  <section className="card overflow-hidden">
    <div className="grid min-h-[340px] grid-cols-[minmax(0,1fr)] place-items-center bg-[linear-gradient(#dfe6e2_0_72%,#c8d2cc_72%)] p-4 sm:p-6">
      {children}
    </div>
    <div className="flex flex-wrap items-end justify-between gap-5 border-t border-line p-5">
      <div className="max-w-[46ch]">
        <h2 className="text-xl font-semibold">{title}</h2>
        <p className="text-soft">{help}</p>
      </div>
      <div className="flex max-w-full flex-wrap items-center gap-2">{controls}</div>
    </div>
  </section>
)

export const Slider = ({
  label,
  value,
  show,
  ...rest
}: {
  label: string
  value: number
  show: string
  min: number
  max: number
  step: number
  onChange: (v: number) => void
}) => (
  <label className="flex w-64 max-w-full flex-col text-sm font-medium">
    <span className="flex justify-between gap-4">
      {label}
      <span className="font-mono font-normal">{show}</span>
    </span>
    <input
      type="range"
      {...rest}
      value={value}
      onChange={(e) => rest.onChange(Number(e.target.value))}
      className="mt-1.5 accent-[var(--color-pen)]"
    />
  </label>
)
